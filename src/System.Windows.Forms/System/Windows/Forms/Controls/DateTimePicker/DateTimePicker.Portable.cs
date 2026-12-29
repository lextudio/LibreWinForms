// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Windows.Forms.VisualStyles;
using LibreWinForms.Platform;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

/// <summary>
///  Stands in for the date and time picker of comctl32: paints the parts of the date, edits them and opens the calendar.
/// </summary>
public partial class DateTimePicker : IPortableMessageTarget
{
    /// <summary>The check box is off: there is no date.</summary>
    private bool _portableNone;

    /// <summary>The part that the keys change, as an index into the parts of the format, or -1.</summary>
    private int _portablePart = -1;

    /// <summary>The digits typed for the part so far.</summary>
    private string _portableDigits = string.Empty;
    private PortableSpin? _portableSpin;
    private PortableCalendarDropDown? _portableDropDown;

    private sealed class PortableSpin(PortablePointerDispatchContext dispatch, int direction)
    {
        internal PortablePointerDispatchContext Dispatch { get; } = dispatch;
        internal int Direction { get; } = direction;
        internal IDisposable? Timer { get; set; }
    }

    /// <summary>A part of the format: a field of the date (d, M, y, h, H, m, s, t), or other text (the kind 0).</summary>
    private readonly record struct PortablePart(char Kind, int Length, string Text)
    {
        internal bool IsField => Kind is not ('\0' or 'g');
        internal int MaximumDigits => Kind == 'y' && Length > 2 ? 4 : 2;
    }

    bool IPortableMessageTarget.TryProcessPortableMessage(uint message, WPARAM wParam, LPARAM lParam, out LRESULT result)
    {
        result = (LRESULT)1;
        switch (message)
        {
            // The fields of the control hold what these set.
            case PInvoke.DTM_SETSYSTEMTIME:
                _portableNone = (uint)(nuint)wParam == (uint)NMDATETIMECHANGE_FLAGS.GDT_NONE && ShowCheckBox;
                _portableDigits = string.Empty;
                Invalidate();
                _portableDropDown?.ShowValue();
                return true;
            case PInvoke.DTM_GETSYSTEMTIME:
                result = (LRESULT)(nint)(uint)GetPortableSystemTime(lParam);
                return true;
            case PInvoke.DTM_SETFORMATW:
                _portablePart = -1;
                _portableDigits = string.Empty;
                Invalidate();
                return true;
            case PInvoke.DTM_SETRANGE:
            case PInvoke.DTM_SETMCCOLOR:
                _portableDropDown?.ApplyStyle();
                return true;
            case PInvoke.DTM_CLOSEMONTHCAL:
                _portableDropDown?.RequestClose();
                return true;
            case PInvoke.DTM_GETMONTHCAL:
                result = default;
                return true;
            case PInvokeCore.WM_SYSKEYDOWN when (Keys)(int)wParam == Keys.Down:
                OpenPortableCalendar();
                return true;
            default:
                result = default;
                return false;
        }
    }

    private unsafe NMDATETIMECHANGE_FLAGS GetPortableSystemTime(LPARAM time)
    {
        *(SYSTEMTIME*)(nint)time = (SYSTEMTIME)Value;
        return _portableNone ? NMDATETIMECHANGE_FLAGS.GDT_NONE : NMDATETIMECHANGE_FLAGS.GDT_VALID;
    }

    /// <summary>The text of the native window is the date as it is shown.</summary>
    internal override string WindowText
    {
        get => IsHandleCreated ? string.Concat(GetPortableParts(Value).Select(static part => part.Text)) : base.WindowText;
        set => base.WindowText = value;
    }

    private List<PortablePart> GetPortableParts(DateTime value)
    {
        CultureInfo culture = MonthCalendar.GetPortableDateCulture();
        DateTimeFormatInfo names = culture.DateTimeFormat;
        bool custom = _format == DateTimePickerFormat.Custom && !string.IsNullOrEmpty(_customFormat);
        string format = _format switch
        {
            DateTimePickerFormat.Long => names.LongDatePattern,
            DateTimePickerFormat.Time => names.LongTimePattern,
            _ => custom ? _customFormat! : names.ShortDatePattern,
        };

        List<PortablePart> parts = [];
        StringBuilder literal = new();
        bool hasDay = false;
        for (int i = 0; i < format.Length;)
        {
            char kind = format[i];
            if (kind == '\'')
            {
                // Quoted text; two quotes stand for one.
                int end = i + 1;
                while (end < format.Length)
                {
                    if (format[end] != '\'')
                    {
                        literal.Append(format[end++]);
                    }
                    else if (end + 1 < format.Length && format[end + 1] == '\'')
                    {
                        literal.Append('\'');
                        end += 2;
                    }
                    else
                    {
                        break;
                    }
                }

                i = end + 1;
                continue;
            }

            if (!"dMyhHmstg".Contains(kind))
            {
                // The separators of the culture are only in its own formats.
                string text = custom ? kind.ToString()
                    : kind == '/' ? names.DateSeparator
                    : kind == ':' ? names.TimeSeparator
                    : kind == '\\' ? string.Empty
                    : kind.ToString();
                literal.Append(text);
                i++;
                continue;
            }

            int length = 1;
            while (i + length < format.Length && format[i + length] == kind)
            {
                length++;
            }

            i += length;
            EndLiteral();
            hasDay |= kind == 'd' && length <= 2;
            parts.Add(new(kind, length, string.Empty));
        }

        EndLiteral();
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Kind != 0)
            {
                parts[i] = parts[i] with
                {
                    Text = i == _portablePart && _portableDigits.Length > 0 ? _portableDigits : GetText(parts[i]),
                };
            }
        }

        return parts;

        void EndLiteral()
        {
            if (literal.Length > 0)
            {
                parts.Add(new('\0', 0, literal.ToString()));
                literal.Clear();
            }
        }

        string GetText(in PortablePart part)
        {
            int length = part.Length;
            switch (part.Kind)
            {
                case 'y':
                    int year = names.Calendar.GetYear(value);
                    return length switch
                    {
                        1 => (year % 100).ToString(CultureInfo.InvariantCulture),
                        2 => (year % 100).ToString("00", CultureInfo.InvariantCulture),
                        _ => year.ToString("0000", CultureInfo.InvariantCulture),
                    };
                case 'M' when length >= 4 && hasDay:
                    // Many languages have another form of the name beside a day, which .NET gives only together with one.
                    return value.ToString("dd MMMM", culture)[3..];
                case 't':
                    string designator = value.Hour < 12 ? names.AMDesignator : names.PMDesignator;
                    return length == 1 && designator.Length > 0 ? designator[..1] : designator;
                case 'h' or 'H' or 'm' or 's':
                    length = Math.Min(length, 2);
                    break;
                case 'd' or 'M':
                    length = Math.Min(length, 4);
                    break;
            }

            return value.ToString(length == 1 ? $"%{part.Kind}" : new string(part.Kind, length), culture);
        }
    }

    private Rectangle GetPortableButtonBounds()
    {
        Rectangle content = Rectangle.Inflate(ClientRectangle, -1, -1);
        int width = Math.Min(Math.Max(0, content.Width), SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi));
        return new(IsPortableFromRight ? content.X : content.Right - width, content.Y, width, Math.Max(0, content.Height));
    }

    private bool IsPortableFromRight => RightToLeft == RightToLeft.Yes;

    private Rectangle GetPortableSpinBounds(int direction)
    {
        Rectangle button = GetPortableButtonBounds();
        int upper = button.Height / 2;
        return direction > 0
            ? button with { Height = upper }
            : new(button.X, button.Y + upper, button.Width, button.Height - upper);
    }

    private Rectangle GetPortableCheckBounds()
    {
        if (!ShowCheckBox)
        {
            return Rectangle.Empty;
        }

        int size = Math.Min(LogicalToDeviceUnits(13), Math.Max(0, ClientSize.Height - 4));
        int margin = LogicalToDeviceUnits(4);
        return new(IsPortableFromRight ? ClientSize.Width - margin - size : margin, (ClientSize.Height - size) / 2, size, size);
    }

    /// <summary>The parts with their places, from the left in every direction of reading, as dates are written.</summary>
    private List<(PortablePart Part, Rectangle Bounds)> GetPortableLayout()
    {
        List<PortablePart> parts = GetPortableParts(Value);
        int[] widths = [.. parts.Select(part => MeasurePart(part.Text))];
        int margin = LogicalToDeviceUnits(4);
        Rectangle check = GetPortableCheckBounds();
        int indent = check.IsEmpty ? margin : check.Width + 2 * margin;
        int x = IsPortableFromRight ? ClientSize.Width - indent - widths.Sum() : indent;
        List<(PortablePart, Rectangle)> layout = [];

        int MeasurePart(string text)
        {
            if (text.Length == 0)
            {
                return 0;
            }

            // Measuring leaves out the spaces at the end of a text.
            int width = Measure(text);
            return char.IsWhiteSpace(text[^1]) ? Math.Max(width, Measure(text + ".") - Measure(".")) : width;
        }

        int Measure(string text) => TextRenderer.MeasureText(text, Font, TextRenderer.MaxSize, PortableTextFlags).Width;

        for (int i = 0; i < parts.Count; i++)
        {
            layout.Add((parts[i], new(x, 1, widths[i], Math.Max(0, ClientSize.Height - 2))));
            x += widths[i];
        }

        return layout;
    }

    private const TextFormatFlags PortableTextFlags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
        | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        Rectangle bounds = ClientRectangle;
        using (SolidBrush back = new(Enabled ? BackColor : SystemColors.Control))
        {
            graphics.FillRectangle(back, bounds);
        }

        bool focused = Focused && Enabled;
        int selected = focused && !_portableNone ? GetPortableSelectedPart() : -1;
        Color text = Enabled && !_portableNone ? ForeColor : SystemColors.GrayText;
        Rectangle button = GetPortableButtonBounds();
        Rectangle content = Rectangle.Inflate(bounds, -1, -1);
        content = IsPortableFromRight
            ? Rectangle.FromLTRB(button.Right, content.Top, content.Right, content.Bottom)
            : Rectangle.FromLTRB(content.Left, content.Top, Math.Max(content.Left, button.Left), content.Bottom);
        GraphicsState state = graphics.Save();
        try
        {
            graphics.SetClip(content, CombineMode.Intersect);
            List<(PortablePart Part, Rectangle Bounds)> layout = GetPortableLayout();
            for (int i = 0; i < layout.Count; i++)
            {
                (PortablePart part, Rectangle place) = layout[i];
                Color color = text;
                if (i == selected)
                {
                    int height = Math.Min(place.Height, FontHeight);
                    using SolidBrush highlight = new(SystemColors.Highlight);
                    graphics.FillRectangle(highlight, place.X, place.Y + (place.Height - height) / 2, place.Width, height);
                    color = SystemColors.HighlightText;
                }

                TextRenderer.DrawText(graphics, part.Text, Font, place, color, PortableTextFlags | TextFormatFlags.NoClipping);
            }

            if (GetPortableCheckBounds() is { IsEmpty: false } check)
            {
                CheckBoxRenderer.DrawCheckBox(graphics, check.Location, (Enabled, _portableNone) switch
                {
                    (true, false) => CheckBoxState.CheckedNormal,
                    (true, true) => CheckBoxState.UncheckedNormal,
                    (false, false) => CheckBoxState.CheckedDisabled,
                    _ => CheckBoxState.UncheckedDisabled,
                });
                if (focused && selected < 0)
                {
                    ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(check, 1, 1));
                }
            }
        }
        finally
        {
            graphics.Restore(state);
        }

        if (button is { Width: > 0, Height: > 0 })
        {
            if (ShowUpDown)
            {
                foreach (int direction in new[] { 1, -1 })
                {
                    if (VisualStyleRenderer.IsSupported)
                    {
                        VisualStyleElement spin = direction > 0 ? VisualStyleElement.Spin.Up.Normal : VisualStyleElement.Spin.Down.Normal;
                        new VisualStyleRenderer(spin.ClassName, spin.Part, !Enabled ? 4
                            : _portableSpin?.Direction == direction ? 3 : 1).DrawBackground(graphics, GetPortableSpinBounds(direction));
                        continue;
                    }

                    ControlPaint.DrawScrollButton(graphics, GetPortableSpinBounds(direction),
                        direction > 0 ? ScrollButton.Up : ScrollButton.Down,
                        !Enabled ? ButtonState.Inactive : _portableSpin?.Direction == direction ? ButtonState.Pushed : ButtonState.Normal);
                }
            }
            else if (ComboBoxRenderer.IsSupported)
            {
                VisualStyleElement arrow = IsPortableFromRight
                    ? VisualStyleElement.ComboBox.DropDownButtonLeft.Normal
                    : VisualStyleElement.ComboBox.DropDownButtonRight.Normal;
                new VisualStyleRenderer(arrow.ClassName, arrow.Part, (int)(!Enabled ? ComboBoxState.Disabled
                    : _portableDropDown is not null ? ComboBoxState.Pressed : ComboBoxState.Normal)).DrawBackground(graphics, button);
            }
            else
            {
                ControlPaint.DrawComboButton(graphics, button,
                    !Enabled ? ButtonState.Inactive : _portableDropDown is not null ? ButtonState.Pushed : ButtonState.Normal);
            }
        }

        ControlPaint.DrawBorder(graphics, bounds, !VisualStyleRenderer.IsSupported ? SystemColors.WindowFrame
            : new VisualStyleRenderer(VisualStyleElement.TextBox.TextEdit.Normal).GetColor(ColorProperty.BorderColor), ButtonBorderStyle.Solid);
        base.OnPaint(e);
    }

    /// <summary>The part that has the focus, at first the first one that is a field; -1 without any.</summary>
    private int GetPortableSelectedPart()
    {
        List<PortablePart> parts = GetPortableParts(Value);
        if (_portablePart < 0 || _portablePart >= parts.Count || !parts[_portablePart].IsField)
        {
            _portablePart = parts.FindIndex(static part => part.IsField);
        }

        return _portablePart;
    }

    private void SelectPortablePart(int index)
    {
        if (index != _portablePart)
        {
            CommitPortableDigits();
            _portablePart = index;
            Invalidate();
        }
    }

    private void MovePortablePart(int direction)
    {
        int selected = GetPortableSelectedPart();
        List<PortablePart> parts = GetPortableParts(Value);
        for (int i = 1; selected >= 0 && i <= parts.Count; i++)
        {
            int next = (selected + direction * i + parts.Count * 2) % parts.Count;
            if (parts[next].IsField)
            {
                SelectPortablePart(next);
                return;
            }
        }
    }

    /// <summary>Changes the date for the user: DTN_DATETIMECHANGE.</summary>
    private unsafe void ChangePortableValue(DateTime value, bool none = false)
    {
        value = value < MinDate ? MinDate : value > MaxDate ? MaxDate : value;
        _portableDigits = string.Empty;
        Invalidate();
        if (value == Value && none == _portableNone)
        {
            return;
        }

        _portableNone = none;
        NMDATETIMECHANGE change = new()
        {
            dwFlags = none ? NMDATETIMECHANGE_FLAGS.GDT_NONE : NMDATETIMECHANGE_FLAGS.GDT_VALID,
            st = (SYSTEMTIME)value,
        };
        Message message = Message.Create(Handle, 0, 0, (nint)(&change));
        WmDateTimeChange(ref message);
        _portableDropDown?.ShowValue();
    }

    private static DateTime AddPortable(DateTime date, int years)
        => date.AddYears(Math.Clamp(date.Year + years, 1, 9999) - date.Year);

    private void SpinPortable(int change)
    {
        CommitPortableDigits();
        int selected = GetPortableSelectedPart();
        if (selected < 0 || _portableNone || !IsHandleCreated)
        {
            return;
        }

        DateTime value = Value;
        ChangePortableValue(GetPortableParts(value)[selected].Kind switch
        {
            'd' => value.AddDays(Wrap(value.Day - 1, DateTime.DaysInMonth(value.Year, value.Month)) - value.Day + 1),
            'M' => value.AddMonths(Wrap(value.Month - 1, 12) - value.Month + 1),
            'y' => AddPortable(value, change),
            'h' or 'H' => value.AddHours(Wrap(value.Hour, 24) - value.Hour),
            'm' => value.AddMinutes(Wrap(value.Minute, 60) - value.Minute),
            's' => value.AddSeconds(Wrap(value.Second, 60) - value.Second),
            't' => value.AddHours(value.Hour < 12 ? 12 : -12),
            _ => value,
        });

        int Wrap(int number, int count) => (number + change + count) % count;
    }

    // Home and End: the smallest and the largest value of the part.
    private void SetPortableLimit(bool last)
    {
        CommitPortableDigits();
        int selected = GetPortableSelectedPart();
        if (selected < 0 || _portableNone)
        {
            return;
        }

        DateTime value = Value;
        ChangePortableValue(GetPortableParts(value)[selected].Kind switch
        {
            'd' => value.AddDays((last ? DateTime.DaysInMonth(value.Year, value.Month) : 1) - value.Day),
            'M' => value.AddMonths((last ? 12 : 1) - value.Month),
            'y' => AddPortable(value, (last ? MaxDate.Year : MinDate.Year) - value.Year),
            'h' or 'H' => value.AddHours((last ? 23 : 0) - value.Hour),
            'm' => value.AddMinutes((last ? 59 : 0) - value.Minute),
            's' => value.AddSeconds((last ? 59 : 0) - value.Second),
            't' when value.Hour < 12 == last => value.AddHours(last ? 12 : -12),
            _ => value,
        });
    }

    private void TypePortable(char character)
    {
        if (character == ' ' && ShowCheckBox && (_portableNone || GetPortableSelectedPart() < 0))
        {
            ChangePortableValue(Value, none: !_portableNone);
            return;
        }

        int selected = GetPortableSelectedPart();
        if (selected < 0 || _portableNone)
        {
            return;
        }

        List<PortablePart> parts = GetPortableParts(Value);
        PortablePart part = parts[selected];
        if (part.Kind == 't')
        {
            DateTimeFormatInfo names = CultureInfo.CurrentCulture.DateTimeFormat;
            bool afternoon = Starts(names.PMDesignator, 'P');
            if ((afternoon || Starts(names.AMDesignator, 'A')) && afternoon != Value.Hour >= 12)
            {
                ChangePortableValue(Value.AddHours(afternoon ? 12 : -12));
            }

            return;
        }

        if (!char.IsAsciiDigit(character))
        {
            // The separator after a part goes on to the next one.
            if (selected + 1 < parts.Count && parts[selected + 1] is { Kind: '\0' } next && next.Text.TrimStart().StartsWith(character))
            {
                MovePortablePart(1);
            }

            return;
        }

        _portableDigits += character;
        Invalidate();
        if (_portableDigits.Length >= part.MaximumDigits
            || (part.Kind != 'y' && int.Parse(_portableDigits, CultureInfo.InvariantCulture) * 10 > GetLimit(part.Kind)))
        {
            CommitPortableDigits();
        }

        bool Starts(string designator, char letter) => char.ToUpperInvariant(character) == letter
            || (designator.Length > 0 && char.ToUpper(character, CultureInfo.CurrentCulture) == char.ToUpper(designator[0], CultureInfo.CurrentCulture));
    }

    private static int GetLimit(char kind) => kind switch
    {
        'd' => 31,
        'M' or 'h' => 12,
        'H' => 23,
        _ => 59,
    };

    /// <summary>Takes the digits typed so far, if they are a value of the part.</summary>
    private void CommitPortableDigits()
    {
        string digits = _portableDigits;
        if (digits.Length == 0)
        {
            return;
        }

        _portableDigits = string.Empty;
        Invalidate();
        int selected = GetPortableSelectedPart();
        if (selected < 0 || !IsHandleCreated)
        {
            return;
        }

        DateTime value = Value;
        int number = int.Parse(digits, CultureInfo.InvariantCulture);
        char kind = GetPortableParts(value)[selected].Kind;
        if (kind == 'y')
        {
            Calendar calendar = MonthCalendar.GetPortableDateCulture().DateTimeFormat.Calendar;
            int year = digits.Length <= 2 ? calendar.ToFourDigitYear(number) : number;
            ChangePortableValue(AddPortable(value, year - calendar.GetYear(value)));
            return;
        }

        if (number > GetLimit(kind) || (number == 0 && kind is 'd' or 'M' or 'h')
            || (kind == 'd' && number > DateTime.DaysInMonth(value.Year, value.Month)))
        {
            return;
        }

        ChangePortableValue(kind switch
        {
            'd' => value.AddDays(number - value.Day),
            'M' => value.AddMonths(number - value.Month),
            'h' => value.AddHours(number % 12 + (value.Hour < 12 ? 0 : 12) - value.Hour),
            'H' => value.AddHours(number - value.Hour),
            'm' => value.AddMinutes(number - value.Minute),
            _ => value.AddSeconds(number - value.Second),
        });
    }

    internal override bool ProcessPortableDefaultKeyMessage(ref Message message)
    {
        if (!Enabled)
        {
            return false;
        }

        if (message.MsgInternal == PInvokeCore.WM_CHAR)
        {
            TypePortable((char)(nuint)message.WParamInternal);
            return true;
        }

        if (message.MsgInternal != PInvokeCore.WM_KEYDOWN && message.MsgInternal != PInvokeCore.WM_SYSKEYDOWN)
        {
            return false;
        }

        Keys key = (Keys)(int)message.WParamInternal;
        if (key == Keys.F4 || ((ModifierKeys & Keys.Alt) != 0 && key is Keys.Down or Keys.Up))
        {
            TogglePortableCalendar();
            return true;
        }

        if ((ModifierKeys & Keys.Alt) != 0)
        {
            return false;
        }

        switch (key)
        {
            case Keys.Left:
                MovePortablePart(-1);
                return true;
            case Keys.Right:
                MovePortablePart(1);
                return true;
            case Keys.Up or Keys.Add:
                SpinPortable(1);
                return true;
            case Keys.Down or Keys.Subtract:
                SpinPortable(-1);
                return true;
            case Keys.Home:
                SetPortableLimit(last: false);
                return true;
            case Keys.End:
                SetPortableLimit(last: true);
                return true;
            default:
                return false;
        }
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        // The default button must see what was typed.
        if ((keyData & Keys.KeyCode) == Keys.Enter)
        {
            CommitPortableDigits();
        }

        return base.ProcessDialogKey(keyData);
    }

    internal override bool ProcessPortableMouseDownDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (e.Button != MouseButtons.Left || !Enabled)
        {
            return context.IsCurrent;
        }

        EndPortableSpin();
        CommitPortableDigits();
        if (!context.IsCurrentPress)
        {
            return context.IsCurrent;
        }

        if (GetPortableButtonBounds().Contains(e.Location))
        {
            if (!ShowUpDown)
            {
                TogglePortableCalendar();
            }
            else if (!_portableNone)
            {
                PortableSpin spin = new(context, GetPortableSpinBounds(1).Contains(e.Location) ? 1 : -1);
                _portableSpin = spin;
                Invalidate();
                RunPortableSpin(spin, first: true);
            }
        }
        else if (_portableDropDown is { } open)
        {
            open.RequestClose();
        }
        else if (Rectangle.Inflate(GetPortableCheckBounds(), 2, 2).Contains(e.Location) && ShowCheckBox)
        {
            ChangePortableValue(Value, none: !_portableNone);
        }
        else if (!_portableNone)
        {
            SelectPortablePartAt(e.X);
        }

        return context.IsCurrent;
    }

    private void SelectPortablePartAt(int x)
    {
        int nearest = -1, distance = int.MaxValue;
        List<(PortablePart Part, Rectangle Bounds)> layout = GetPortableLayout();
        for (int i = 0; i < layout.Count; i++)
        {
            (PortablePart part, Rectangle bounds) = layout[i];
            int away = x < bounds.X ? bounds.X - x : x >= bounds.Right ? x - bounds.Right + 1 : 0;
            if (part.IsField && away < distance)
            {
                (nearest, distance) = (i, away);
            }
        }

        SelectPortablePart(nearest);
    }

    private void RunPortableSpin(PortableSpin spin, bool first)
    {
        spin.Timer?.Dispose();
        spin.Timer = null;
        if (IsCurrent())
        {
            SpinPortable(spin.Direction);
        }

        // The handlers may have ended the press.
        if (IsCurrent())
        {
            spin.Timer = LibrePlatform.Current.Timers.Start(
                TimeSpan.FromMilliseconds(first ? 500 : 100),
                repeating: false,
                () => RunPortableSpin(spin, first: false));
        }

        bool IsCurrent() => ReferenceEquals(_portableSpin, spin) && spin.Dispatch.IsCurrentPress;
    }

    private void EndPortableSpin()
    {
        if (_portableSpin is { } spin)
        {
            _portableSpin = null;
            spin.Timer?.Dispose();
            Invalidate();
        }
    }

    internal override void InvokePortableMouseUp(MouseEventArgs e, bool? nativeDoubleClick,
        bool nativeClickEligible, Func<bool>? isCurrentRelease)
    {
        if (e.Button == MouseButtons.Left)
        {
            EndPortableSpin();
        }

        base.InvokePortableMouseUp(e, nativeDoubleClick, nativeClickEligible, isCurrentRelease);
    }

    internal override void OnPortableCaptureReplaced() => EndPortableSpin();

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        EndPortableSpin();
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        CommitPortableDigits();
        EndPortableSpin();
        Invalidate();
        base.OnLostFocus(e);
    }

    internal bool IsPortableDropDownOwner(ToolStripDropDown popup) => ReferenceEquals(_portableDropDown, popup);

    /// <summary>The calendar that is open, or null.</summary>
    internal MonthCalendar? PortableOpenCalendar => _portableDropDown?.Calendar;

    private void TogglePortableCalendar()
    {
        if (_portableDropDown is { } open)
        {
            open.RequestClose();
        }
        else
        {
            OpenPortableCalendar();
        }
    }

    private void OpenPortableCalendar()
    {
        CommitPortableDigits();
        if (ShowUpDown || _portableDropDown is not null || !Enabled || !Visible || !IsHandleCreated
            || GetPortableMenuOwner(this) is not { Visible: true, IsHandleCreated: true })
        {
            return;
        }

        PortableCalendarDropDown popup = new(this);
        _portableDropDown = popup;
        try
        {
            // DTN_DROPDOWN comes before the calendar is shown. Its handler may close it, or the form.
            WmDropDown();
            if (popup.IsSourceLive)
            {
                popup.Open();
            }
        }
        finally
        {
            if (!popup.Visible && !popup.IsDisposed)
            {
                popup.Dispose();
            }
        }
    }

    /// <summary>The calendar below the control.</summary>
    private sealed class PortableCalendarDropDown : ToolStripDropDown
    {
        private readonly DateTimePicker _picker;
        private readonly DateTime _original;
        private readonly bool _originalNone;
        private readonly nint _pickerHandle;
        private readonly List<Control> _path = [];
        private readonly ToolStripControlHost _host;
        private bool _showing;
        private bool _retired;

        internal MonthCalendar Calendar { get; }

        internal PortableCalendarDropDown(DateTimePicker picker)
        {
            _picker = picker;
            _original = picker.Value;
            _originalNone = picker._portableNone;
            _pickerHandle = picker.Handle;
            AutoSize = false;
            Padding = new Padding(1);
            Margin = Padding.Empty;
            Calendar = new MonthCalendar { MaxSelectionCount = 1, Margin = Padding.Empty };
            _host = new ToolStripControlHost(Calendar) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
            Items.Add(_host);
            ApplyStyle();
            ShowValue();
            Calendar.DateChanged += CalendarDateChanged;
            Calendar.DateSelected += (_, _) => Finish(ToolStripDropDownCloseReason.ItemClicked);
            Calendar.PreviewKeyDown += (_, e) => e.IsInputKey |= IsClosingKey(e.KeyData);
            Calendar.KeyDown += CalendarKeyDown;
            for (Control? control = picker; control is not null; control = control.ParentInternal)
            {
                _path.Add(control);
                control.PortableHostedFocusLifetimeChanged += SourceLifetimeChanged;
            }
        }

        internal bool IsSourceLive => !_retired && ReferenceEquals(_picker._portableDropDown, this)
            && _picker is { IsDisposed: false, Disposing: false, Visible: true, Enabled: true, IsHandleCreated: true }
            && _picker.Handle == _pickerHandle;

        private static bool IsClosingKey(Keys keys) => (keys & Keys.KeyCode) is Keys.Enter or Keys.Escape or Keys.F4
            || ((keys & Keys.Alt) != 0 && (keys & Keys.KeyCode) is Keys.Up or Keys.Down);

        /// <summary>Takes over the font, the colors and the range of the picker.</summary>
        internal void ApplyStyle()
        {
            Calendar.Font = _picker.CalendarFont;
            Calendar.ForeColor = _picker._calendarForeColor;
            Calendar.BackColor = _picker._calendarMonthBackground;
            Calendar.TitleBackColor = _picker._calendarTitleBackColor;
            Calendar.TitleForeColor = _picker._calendarTitleForeColor;
            Calendar.TrailingForeColor = _picker._calendarTrailingText;
            Calendar.RightToLeft = _picker.RightToLeft;
            Calendar.RightToLeftLayout = _picker.RightToLeftLayout;
            if (_picker.MinDate <= Calendar.MaxDate)
            {
                Calendar.MinDate = _picker.MinDate;
                Calendar.MaxDate = _picker.MaxDate;
            }
            else
            {
                Calendar.MaxDate = _picker.MaxDate;
                Calendar.MinDate = _picker.MinDate;
            }
        }

        internal void ShowValue()
        {
            if (Calendar.SelectionStart.Date != _picker.Value.Date)
            {
                bool showing = _showing;
                _showing = true;
                try
                {
                    Calendar.SetDate(_picker.Value);
                }
                finally
                {
                    _showing = showing;
                }
            }
        }

        internal void Open()
        {
            // The calendar knows its size once it has a handle.
            _ = Calendar.Handle;
            Calendar.Size = Calendar.PreferredSize;
            _host.Size = Calendar.Size;
            Size = new Size(Calendar.Width + Padding.Horizontal, Calendar.Height + Padding.Vertical);
            bool right = (_picker.DropDownAlign == LeftRightAlignment.Right) != _picker.IsPortableFromRight;
            Show(_picker, new Point(right ? _picker.Width : 0, _picker.Height),
                right ? ToolStripDropDownDirection.BelowLeft : ToolStripDropDownDirection.BelowRight);
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            if (IsSourceLive)
            {
                FocusPortableHostedControl(Calendar);
                _picker.Invalidate();
            }
            else
            {
                RequestClose();
            }
        }

        private void CalendarDateChanged(object? sender, DateRangeEventArgs e)
        {
            if (!_showing && IsSourceLive)
            {
                // The calendar changes the day and leaves the time.
                _picker.ChangePortableValue(e.Start.Date + _picker.Value.TimeOfDay);
            }
        }

        private void CalendarKeyDown(object? sender, KeyEventArgs e)
        {
            // Enter opens the month that the views of years have selected.
            if (!IsClosingKey(e.KeyData) || (e.KeyCode == Keys.Enter && !Calendar.IsPortableShowingDays))
            {
                return;
            }

            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape && IsSourceLive)
            {
                _picker.ChangePortableValue(_original, _originalNone);
                Finish(ToolStripDropDownCloseReason.Keyboard, accept: false);
            }
            else
            {
                Finish(ToolStripDropDownCloseReason.Keyboard);
            }
        }

        private void Finish(ToolStripDropDownCloseReason reason, bool accept = true)
        {
            // A date that was chosen turns the check box on, also when it is the one from before.
            if (accept && IsSourceLive)
            {
                _picker.ChangePortableValue(Calendar.SelectionStart.Date + _picker.Value.TimeOfDay);
            }

            if (!IsDisposed)
            {
                Close(reason);
            }
        }

        private void SourceLifetimeChanged(bool retiring)
        {
            if (retiring || !IsSourceLive)
            {
                RequestClose();
            }
        }

        internal void RequestClose()
        {
            if (Visible)
            {
                Close();
            }
            else if (!IsDisposed)
            {
                Dispose();
            }
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            base.OnClosed(e);
            Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            bool retire = disposing && !_retired;
            _retired = true;
            if (retire)
            {
                foreach (Control control in _path)
                {
                    control.PortableHostedFocusLifetimeChanged -= SourceLifetimeChanged;
                }
            }

            base.Dispose(disposing);
            if (retire)
            {
                if (ReferenceEquals(_picker._portableDropDown, this))
                {
                    _picker._portableDropDown = null;
                }

                _picker.Invalidate();
                _picker.OnCloseUp(EventArgs.Empty);
            }
        }
    }
}
#endif
