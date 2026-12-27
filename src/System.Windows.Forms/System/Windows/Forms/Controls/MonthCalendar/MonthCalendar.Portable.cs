// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Globalization;
using LibreWinForms.Platform;
using Windows.Win32.UI.Accessibility;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

/// <summary>
///  Stands in for the month calendar of comctl32. The selection, the range and the bold dates are the fields of the control;
///  this class keeps the first month that is shown, paints the calendars and changes the selection for the user.
/// </summary>
public partial class MonthCalendar : IPortableMessageTarget
{
    private const int PortableMaximumCalendars = 12;

    /// <summary>The first day of the first month that is shown, or of a month in the first period of the other views.</summary>
    private DateTime _portableMonth;

    // The end of the selection that stays, and the one that the arrow keys move.
    private DateTime _portableAnchor;
    private DateTime _portableFocus;
    private PortableCalendarPress? _portablePress;
    private PortableCalendarMetrics? _portableMetrics;
    private int _portableWheel;

    private sealed class PortableCalendarPress(PortablePointerDispatchContext dispatch, int direction)
    {
        internal PortablePointerDispatchContext Dispatch { get; } = dispatch;

        /// <summary>-1 and 1 for the buttons, which repeat; 0 while dates are selected.</summary>
        internal int Direction { get; } = direction;
        internal IDisposable? Timer { get; set; }
    }

    /// <summary>The sizes of one calendar, which depend on the font.</summary>
    private sealed record PortableCalendarMetrics(Font Font, CultureInfo Source, CultureInfo Culture, int CellWidth, int CellHeight, int TitleHeight)
    {
        internal int Margin => 4;
        internal int WeekWidth(bool shown) => shown ? CellWidth : 0;
        internal int Width(bool weeks) => 7 * CellWidth + WeekWidth(weeks) + 2 * Margin;

        // The names of the days, six weeks, and a margin below them.
        internal int Height => TitleHeight + 7 * CellHeight + Margin;
    }

    /// <summary>A date in the month view, a month, a year or ten years in the others.</summary>
    private readonly record struct PortableCell(DateTime Start, DateTime End, string Text, int Side)
    {
        /// <summary>-1 and 1 for what belongs to the period before and after the one of the calendar.</summary>
        internal int Side { get; } = Side;
        internal bool Contains(DateTime date) => date.Date >= Start && date.Date <= End;
    }

    private bool IsPortableMonthView => _mcCurView == MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_MONTH;

    internal bool IsPortableShowingDays => IsPortableMonthView;

    private (int Rows, int Columns) PortableGrid => IsPortableMonthView ? (6, 7) : (3, 4);

    private DateTime PortableMinimum => DateTimePicker.EffectiveMinDate(_minDate).Date;

    private DateTime PortableMaximum => DateTimePicker.EffectiveMaxDate(_maxDate).Date;

    private DateTime PortableToday => _todayDateSet ? _todaysDate.Date : Now.Date;

    private int PortableFirstDayOfWeek => _firstDayOfWeek == Day.Default
        ? (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek
        : ((int)_firstDayOfWeek + 1) % 7;

    private (int Columns, int Rows) PortableCalendars
    {
        get
        {
            int columns = Math.Clamp(_dimensions.Width, 1, PortableMaximumCalendars);
            return (columns, Math.Clamp(_dimensions.Height, 1, PortableMaximumCalendars / columns));
        }
    }

    private int PortableCalendarCount => PortableCalendars.Columns * PortableCalendars.Rows;

    /// <summary>
    ///  The culture that names months and years. Calendars whose months are not the Gregorian ones are not supported: for them it is
    ///  the Gregorian calendar of the culture.
    /// </summary>
    internal static CultureInfo GetPortableDateCulture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        if (HasGregorianMonths(culture.Calendar))
        {
            return culture;
        }

        if (culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() is { } calendar)
        {
            CultureInfo gregorian = (CultureInfo)culture.Clone();
            gregorian.DateTimeFormat.Calendar = calendar;
            return gregorian;
        }

        return CultureInfo.InvariantCulture;

        static bool HasGregorianMonths(Calendar calendar) => calendar
            is GregorianCalendar or ThaiBuddhistCalendar or TaiwanCalendar or JapaneseCalendar or KoreanCalendar;
    }

    private PortableCalendarMetrics PortableMetrics
    {
        get
        {
            Font font = Font;
            CultureInfo source = CultureInfo.CurrentCulture;
            if (_portableMetrics is { } known && ReferenceEquals(known.Font, font) && ReferenceEquals(known.Source, source))
            {
                return known;
            }

            CultureInfo culture = GetPortableDateCulture();
            Size digits = Measure("00");
            int width = digits.Width;
            foreach (string name in culture.DateTimeFormat.ShortestDayNames)
            {
                width = Math.Max(width, Measure(name).Width);
            }

            // Four columns must hold the names of the months too.
            int month = culture.DateTimeFormat.AbbreviatedMonthNames.Max(name => Measure(name).Width);
            width = Math.Max(width + LogicalToDeviceUnits(9), (4 * (month + LogicalToDeviceUnits(4)) + 6) / 7);
            return _portableMetrics = new(font, source, culture, width, digits.Height + LogicalToDeviceUnits(2), digits.Height + LogicalToDeviceUnits(10));

            Size Measure(string text) => MeasurePortableText(text, font);
        }
    }

    private static Size MeasurePortableText(string text, Font font)
        => TextRenderer.MeasureText(text, font, TextRenderer.MaxSize, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

    // GetMinReqRect takes the same height for the line with today's date.
    private int PortableFooterHeight => MeasurePortableText(Now.ToShortDateString(), Font).Height + 4;

    private string PortableFooterText => string.Format(SR.MonthCalendarTodayButtonAccessibleName, PortableToday.ToShortDateString());

    private int PortableFooterWidth
        => MeasurePortableText(PortableFooterText, Font).Width + (_showTodayCircle ? PortableMetrics.CellWidth : 0) + 2 * PortableMetrics.Margin;

    bool IPortableMessageTarget.TryProcessPortableMessage(uint message, WPARAM wParam, LPARAM lParam, out LRESULT result)
    {
        if (!IsHandleCreated && !IsDisposed && !Disposing)
        {
            // Like any message to a window that does not exist yet, this one creates it.
            _ = Handle;
        }

        result = (LRESULT)1;
        switch (message)
        {
            case PInvoke.MCM_SETSELRANGE:
                (_portableAnchor, _portableFocus) = (_selectionStart.Date, _selectionEnd.Date);
                ShowPortableDate(_selectionStart);
                ShowPortableDate(_selectionEnd);
                Invalidate();
                return true;
            case PInvoke.MCM_SETRANGE:
                SetPortableUnit(PortableUnit(_portableMonth));
                Invalidate();
                return true;

            // The fields of the control hold what these set.
            case PInvoke.MCM_SETFIRSTDAYOFWEEK:
            case PInvoke.MCM_SETCOLOR:
            case PInvoke.MCM_SETTODAY:
            case PInvoke.MCM_SETDAYSTATE:
                Invalidate();
                return true;
            case PInvoke.MCM_SETMAXSELCOUNT:
            case PInvoke.MCM_SETMONTHDELTA:
                return true;
            case PInvoke.MCM_GETMAXTODAYWIDTH:
                result = (LRESULT)(_showToday ? PortableFooterWidth : 0);
                return true;
            default:
                return TryGetPortableStructure(message, wParam, lParam, out result);
        }
    }

    private unsafe bool TryGetPortableStructure(uint message, WPARAM wParam, LPARAM lParam, out LRESULT result)
    {
        result = (LRESULT)1;
        switch (message)
        {
            case PInvoke.MCM_GETMINREQRECT:
                PortableCalendarMetrics metrics = PortableMetrics;
                *(RECT*)(nint)lParam = new Rectangle(0, 0, metrics.Width(_showWeekNumbers), metrics.Height + (_showToday ? PortableFooterHeight : 0));
                return true;
            case PInvoke.MCM_GETTODAY:
                *(SYSTEMTIME*)(nint)lParam = (SYSTEMTIME)PortableToday;
                return true;
            case PInvoke.MCM_GETMONTHRANGE:
                (DateTime start, DateTime end) = GetPortableRange(visible: (uint)(nuint)wParam == PInvoke.GMR_VISIBLE);
                SYSTEMTIME* times = (SYSTEMTIME*)(nint)lParam;
                times[0] = (SYSTEMTIME)start;
                times[1] = (SYSTEMTIME)end;
                result = (LRESULT)(GetIndexInMonths(start, end) + 1);
                return true;
            case PInvoke.MCM_HITTEST:
                HitTestPortable(ref *(MCHITTESTINFO*)(nint)lParam);
                return true;
            case PInvoke.MCM_GETCALENDARGRIDINFO:
                result = (LRESULT)(GetPortableGridInfo(ref *(MCGRIDINFO*)(nint)lParam) ? 1 : 0);
                return true;
            default:
                result = default;
                return false;
        }
    }

    // Units: what one calendar shows, counted from the year 0. The views show a month, a year, ten and a hundred years.
    private int PortableUnitMonths => _mcCurView switch
    {
        MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_MONTH => 1,
        MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_YEAR => 12,
        MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_DECADE => 120,
        _ => 1200,
    };

    /// <summary>What one cell of the other views stands for, in months.</summary>
    private int PortableCellMonths => PortableUnitMonths / (_mcCurView == MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_YEAR ? 12 : 10);

    private static int PortableMonthIndex(DateTime date) => date.Year * 12 + date.Month - 1;

    private int PortableUnit(DateTime date) => PortableMonthIndex(date) / PortableUnitMonths;

    private static DateTime PortableMonthStart(int index)
        => index < 12 ? DateTime.MinValue : index >= 120000 ? DateTime.MaxValue.Date : new(index / 12, index % 12 + 1, 1);

    /// <summary>The last day of the months that end before this one.</summary>
    private static DateTime PortableMonthEnd(int next) => next >= 120000 ? DateTime.MaxValue.Date : PortableMonthStart(next).AddDays(-1);

    private void SetPortableUnit(int unit)
    {
        int first = PortableUnit(PortableMinimum);
        int last = Math.Max(first, PortableUnit(PortableMaximum) - PortableCalendarCount + 1);
        unit = Math.Clamp(unit, first, last);
        int months = PortableUnitMonths;
        int index = unit * months + PortableMonthIndex(_portableMonth) % months;
        _portableMonth = PortableMonthStart(Math.Max(index, 12));
        Invalidate();
    }

    private void ShowPortableDate(DateTime date)
    {
        int unit = PortableUnit(date);
        int first = PortableUnit(_portableMonth);
        if (_portableMonth == default || unit < first)
        {
            SetPortableUnit(unit);
        }
        else if (unit >= first + PortableCalendarCount)
        {
            SetPortableUnit(unit - PortableCalendarCount + 1);
        }
    }

    private (DateTime Start, DateTime End) GetPortableRange(bool visible)
    {
        int unit = PortableUnit(_portableMonth);
        int months = PortableUnitMonths;
        int count = PortableCalendarCount;
        DateTime start = PortableMonthStart(unit * months);
        DateTime end = PortableMonthEnd((unit + count) * months);
        if (!visible && IsPortableMonthView)
        {
            start = GetPortableGridStart(0);
            end = GetPortableGridStart(count - 1).AddDays(41);
        }

        return (start, end);
    }

    private DateTime GetPortableGridStart(int calendar)
    {
        DateTime first = PortableMonthStart(PortableMonthIndex(_portableMonth) + calendar);
        return first.AddDays(-(((int)first.DayOfWeek - PortableFirstDayOfWeek + 7) % 7));
    }

    /// <summary>What a cell shows, or null for one that stays empty.</summary>
    private PortableCell? GetPortableCell(int calendar, int row, int column)
    {
        (int rows, int columns) = PortableGrid;
        if (calendar < 0 || calendar >= PortableCalendarCount || row < 0 || row >= rows || column < 0 || column >= columns)
        {
            return null;
        }

        CultureInfo culture = PortableMetrics.Culture;
        int cell = row * columns + column;
        int unit = PortableUnit(_portableMonth) + calendar;
        DateTime start, end;
        int side;
        string text;
        if (IsPortableMonthView)
        {
            start = end = GetPortableGridStart(calendar).AddDays(cell);
            side = PortableUnit(start).CompareTo(unit);
            text = start.Day.ToString(CultureInfo.CurrentCulture);
        }
        else
        {
            // Ten years and ten times ten begin with the one before them.
            bool year = _mcCurView == MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_YEAR;
            int months = PortableCellMonths;
            int index = unit * PortableUnitMonths + (year ? cell : cell - 1) * months;
            if (index < 12 || index >= 120000)
            {
                return null;
            }

            start = PortableMonthStart(index);
            end = PortableMonthEnd(index + months);
            side = year || cell is > 0 and < 11 ? 0 : cell == 0 ? -1 : 1;
            text = year
                ? start.ToString("MMM", culture)
                : months == 12 ? YearOf(start) : $"{YearOf(start)}-\n{YearOf(end)}";
        }

        // The days beside a month only before the first and after the last one.
        if ((side < 0 && calendar != 0) || (side > 0 && calendar != PortableCalendarCount - 1)
            || end < PortableMinimum || start > PortableMaximum)
        {
            return null;
        }

        return new(start, end, text, side);

        string YearOf(DateTime date) => date.ToString("yyyy", culture);
    }

    private string GetPortableTitle(int calendar)
    {
        CultureInfo culture = PortableMetrics.Culture;
        int unit = PortableUnit(_portableMonth) + calendar;
        int months = PortableUnitMonths;
        DateTime start = PortableMonthStart(unit * months);
        return _mcCurView switch
        {
            MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_MONTH => start.ToString("Y", culture),
            MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_YEAR => start.ToString("yyyy", culture),
            _ => $"{start.ToString("yyyy", culture)}-{PortableMonthEnd((unit + 1) * months).ToString("yyyy", culture)}",
        };
    }

    private string GetPortableWeekNumber(int calendar, int row)
    {
        if (!_showWeekNumbers || !IsPortableMonthView)
        {
            return string.Empty;
        }

        for (int column = 0; column < 7; column++)
        {
            if (GetPortableCell(calendar, row, column) is not null)
            {
                CultureInfo culture = PortableMetrics.Culture;
                DateTime first = GetPortableGridStart(calendar).AddDays(row * 7);
                return culture.Calendar.GetWeekOfYear(first, culture.DateTimeFormat.CalendarWeekRule, (DayOfWeek)PortableFirstDayOfWeek)
                    .ToString(CultureInfo.CurrentCulture);
            }
        }

        return string.Empty;
    }

    private bool IsPortableBold(DateTime date)
    {
        int bit = 1 << (date.Day - 1);
        return ((_monthsOfYear[date.Month - 1] | _datesToBoldMonthly) & bit) != 0 || _boldDates.Exists(bold => bold.Date == date);
    }

    /// <summary>Turns a rectangle around in a control that is laid out from the right.</summary>
    private Rectangle MirrorPortable(Rectangle bounds)
        => IsMirrored ? bounds with { X = ClientSize.Width - bounds.Right } : bounds;

    private Rectangle GetPortableCalendarBounds(int calendar)
    {
        PortableCalendarMetrics metrics = PortableMetrics;
        (int columns, int rows) = PortableCalendars;
        int width = metrics.Width(_showWeekNumbers);
        int height = metrics.Height;
        int left = Math.Max(0, (ClientSize.Width - (columns * (width + InsertWidthSize) - InsertWidthSize)) / 2);
        return new(left + calendar % columns * (width + InsertWidthSize), calendar / columns * (height + InsertHeightSize), width, height);
    }

    // The rectangles before they are mirrored.
    private Rectangle GetPortableTitleBounds(int calendar)
        => GetPortableCalendarBounds(calendar) with { Height = PortableMetrics.TitleHeight };

    private Rectangle GetPortableButtonBounds(bool next)
    {
        Rectangle title = GetPortableTitleBounds(next ? PortableCalendars.Columns - 1 : 0);
        int size = Math.Min(title.Height, LogicalToDeviceUnits(22));
        return new(next ? title.Right - size : title.X, title.Y + (title.Height - size) / 2, size, size);
    }

    private Rectangle GetPortableBodyBounds(int calendar)
    {
        PortableCalendarMetrics metrics = PortableMetrics;
        Rectangle bounds = GetPortableCalendarBounds(calendar);
        int weeks = IsPortableMonthView ? metrics.WeekWidth(_showWeekNumbers) : 0;
        int names = IsPortableMonthView ? metrics.CellHeight : 0;
        return new(
            bounds.X + metrics.Margin + weeks,
            bounds.Y + metrics.TitleHeight + names,
            bounds.Width - 2 * metrics.Margin - weeks,
            7 * metrics.CellHeight - names);
    }

    /// <summary>The cells; the row -1 has the names of the days, the column -1 the numbers of the weeks.</summary>
    private Rectangle GetPortableCellBounds(int calendar, int row, int column)
    {
        PortableCalendarMetrics metrics = PortableMetrics;
        Rectangle body = GetPortableBodyBounds(calendar);
        (int rows, int columns) = PortableGrid;
        if (IsPortableMonthView)
        {
            return new(body.X + column * metrics.CellWidth, body.Y + row * metrics.CellHeight, metrics.CellWidth, metrics.CellHeight);
        }

        int left = body.Width * column / columns;
        int top = body.Height * row / rows;
        return new(body.X + left, body.Y + top, body.Width * (column + 1) / columns - left, body.Height * (row + 1) / rows - top);
    }

    private Rectangle GetPortableFooterBounds()
    {
        if (!_showToday)
        {
            return Rectangle.Empty;
        }

        int bottom = GetPortableCalendarBounds(PortableCalendarCount - 1).Bottom;
        int left = GetPortableCalendarBounds(0).X;
        return new(left, bottom, Math.Max(0, ClientSize.Width - 2 * left), PortableFooterHeight);
    }

    private void HitTestPortable(ref MCHITTESTINFO info)
    {
        info.uHit = MCHITTESTINFO_HIT_FLAGS.MCHT_NOWHERE;
        Point point = info.pt;
        if (!ClientRectangle.Contains(point))
        {
            return;
        }

        if (IsMirrored)
        {
            point.X = ClientSize.Width - 1 - point.X;
        }

        foreach (bool next in new[] { false, true })
        {
            Rectangle button = GetPortableButtonBounds(next);
            if (button.Contains(point))
            {
                Set(ref info, next ? MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEBTNNEXT : MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEBTNPREV, button);
                return;
            }
        }

        if (GetPortableFooterBounds() is var footer && footer.Contains(point))
        {
            Set(ref info, MCHITTESTINFO_HIT_FLAGS.MCHT_TODAYLINK, footer);
            return;
        }

        (int rows, int columns) = PortableGrid;
        for (int calendar = 0; calendar < PortableCalendarCount; calendar++)
        {
            Rectangle bounds = GetPortableCalendarBounds(calendar);
            if (!bounds.Contains(point))
            {
                continue;
            }

            info.iOffset = calendar;
            Rectangle title = GetPortableTitleBounds(calendar);
            if (title.Contains(point))
            {
                // The name takes the part before the middle of the text, the year the other one.
                int width = MeasurePortableText(GetPortableTitle(calendar), Font).Width;
                Rectangle text = new(title.X + (title.Width - width) / 2, title.Y, width, title.Height);
                Set(ref info, !text.Contains(point) ? MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEBK
                    : IsPortableMonthView && point.X < text.X + width / 2 ? MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEMONTH
                    : MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEYEAR, title);
                return;
            }

            Set(ref info, MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARBK, bounds);
            bool month = IsPortableMonthView;
            for (int row = month ? -1 : 0; row < rows; row++)
            {
                for (int column = month && _showWeekNumbers && row >= 0 ? -1 : 0; column < columns; column++)
                {
                    Rectangle cell = GetPortableCellBounds(calendar, row, column);
                    if (!cell.Contains(point))
                    {
                        continue;
                    }

                    (info.iRow, info.iCol) = (row, column);
                    if (row < 0)
                    {
                        Set(ref info, MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDAY, cell);
                        info.st = (SYSTEMTIME)GetPortableGridStart(calendar).AddDays(column);
                    }
                    else if (column < 0)
                    {
                        Set(ref info, MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARWEEKNUM, cell);
                        info.st = (SYSTEMTIME)GetPortableGridStart(calendar).AddDays(row * 7);
                    }
                    else if (GetPortableCell(calendar, row, column) is { } found)
                    {
                        Set(ref info, found.Side switch
                        {
                            < 0 => MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDATEPREV,
                            > 0 => MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDATENEXT,
                            _ => MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDATE,
                        }, cell);
                        info.st = (SYSTEMTIME)found.Start;
                    }

                    return;
                }
            }

            return;
        }

        info.uHit = MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARBK;

        void Set(ref MCHITTESTINFO info, MCHITTESTINFO_HIT_FLAGS hit, Rectangle bounds)
        {
            info.uHit = hit;
            info.rc = MirrorPortable(bounds);
        }
    }

    private unsafe bool GetPortableGridInfo(ref MCGRIDINFO info)
    {
        int calendar = info.iCalendar;
        (int rows, int columns) = PortableGrid;
        Rectangle bounds = default;
        (DateTime Start, DateTime End)? dates = null;
        string text = string.Empty;
        switch (info.dwPart)
        {
            case MCGRIDINFO_PART.MCGIP_CALENDARCONTROL:
                bounds = ClientRectangle;
                dates = GetPortableRange(visible: true);
                break;
            case MCGRIDINFO_PART.MCGIP_NEXT:
            case MCGRIDINFO_PART.MCGIP_PREV:
                bounds = GetPortableButtonBounds(next: info.dwPart == MCGRIDINFO_PART.MCGIP_NEXT);
                break;
            case MCGRIDINFO_PART.MCGIP_FOOTER:
                if (!_showToday)
                {
                    return false;
                }

                bounds = GetPortableFooterBounds();
                text = PortableFooterText;
                break;
            default:
                if (calendar < 0 || calendar >= PortableCalendarCount)
                {
                    return false;
                }

                int unit = PortableUnit(_portableMonth) + calendar;
                dates = (PortableMonthStart(unit * PortableUnitMonths), PortableMonthEnd((unit + 1) * PortableUnitMonths));
                switch (info.dwPart)
                {
                    case MCGRIDINFO_PART.MCGIP_CALENDAR:
                        bounds = GetPortableCalendarBounds(calendar);
                        dates = GetShownDates(0, rows) ?? dates;
                        text = GetPortableTitle(calendar);
                        break;
                    case MCGRIDINFO_PART.MCGIP_CALENDARHEADER:
                        bounds = GetPortableTitleBounds(calendar);
                        text = GetPortableTitle(calendar);
                        break;
                    case MCGRIDINFO_PART.MCGIP_CALENDARBODY:
                        bounds = GetPortableBodyBounds(calendar);
                        if (IsPortableMonthView)
                        {
                            bounds = Rectangle.Union(bounds, GetPortableCellBounds(calendar, -1, _showWeekNumbers ? -1 : 0));
                        }

                        dates = GetShownDates(0, rows) ?? dates;
                        break;
                    case MCGRIDINFO_PART.MCGIP_CALENDARROW:
                        if (!IsRow(info.iRow))
                        {
                            return false;
                        }

                        bounds = Rectangle.Union(
                            GetPortableCellBounds(calendar, info.iRow, IsPortableMonthView && _showWeekNumbers ? -1 : 0),
                            GetPortableCellBounds(calendar, info.iRow, columns - 1));
                        dates = info.iRow < 0 ? null : GetShownDates(info.iRow, info.iRow + 1);
                        break;
                    case MCGRIDINFO_PART.MCGIP_CALENDARCELL:
                        if (!IsRow(info.iRow) || info.iCol >= columns || info.iCol < (IsPortableMonthView && _showWeekNumbers ? -1 : 0))
                        {
                            return false;
                        }

                        bounds = GetPortableCellBounds(calendar, info.iRow, info.iCol);
                        dates = null;
                        if (info.iRow < 0)
                        {
                            text = info.iCol < 0 ? string.Empty : GetPortableDayName(info.iCol);
                        }
                        else if (info.iCol < 0)
                        {
                            text = GetPortableWeekNumber(calendar, info.iRow);
                        }
                        else if (GetPortableCell(calendar, info.iRow, info.iCol) is { } cell)
                        {
                            text = cell.Text.Replace("\n", string.Empty);
                            dates = (cell.Start, cell.End);
                        }

                        break;
                    default:
                        return false;
                }

                break;
        }

        if (info.dwFlags.HasFlag(MCGRIDINFO_FLAGS.MCGIF_RECT))
        {
            info.rc = MirrorPortable(bounds);
        }

        if (info.dwFlags.HasFlag(MCGRIDINFO_FLAGS.MCGIF_NAME) && info.cchName > 0)
        {
            Span<char> name = new(info.pszName, (int)info.cchName);
            int length = Math.Min(text.Length, name.Length - 1);
            text.AsSpan(0, length).CopyTo(name);
            name[length] = '\0';
        }

        if (info.dwFlags.HasFlag(MCGRIDINFO_FLAGS.MCGIF_DATE))
        {
            if (dates is not { } range)
            {
                return false;
            }

            info.stStart = (SYSTEMTIME)range.Start;
            info.stEnd = (SYSTEMTIME)range.End;
        }

        return true;

        bool IsRow(int row) => row < rows && row >= (IsPortableMonthView ? -1 : 0);

        (DateTime, DateTime)? GetShownDates(int first, int end)
        {
            PortableCell? start = null, last = null;
            for (int row = first; row < end; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    if (GetPortableCell(calendar, row, column) is { } cell)
                    {
                        start ??= cell;
                        last = cell;
                    }
                }
            }

            return start is null ? null : (start.Value.Start, last!.Value.End);
        }
    }

    private string GetPortableDayName(int column)
        => PortableMetrics.Culture.DateTimeFormat.ShortestDayNames[(PortableFirstDayOfWeek + column) % 7];

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintPortableCalendars(e.Graphics);
        base.OnPaint(e);
    }

    private void PaintPortableCalendars(Graphics graphics)
    {
        PortableCalendarMetrics metrics = PortableMetrics;

        // As on Windows, visual styles have no colors for the title.
        bool themed = Application.RenderWithVisualStyles;
        Color text = Enabled ? ForeColor : SystemColors.GrayText;
        Color title = !Enabled ? SystemColors.GrayText : themed ? ForeColor : _titleForeColor;
        Color trailing = Enabled ? _trailingForeColor : SystemColors.GrayText;
        using (SolidBrush back = new(BackColor))
        {
            graphics.FillRectangle(back, ClientRectangle);
        }

        using Font bold = new(Font, Font.Style | FontStyle.Bold);
        using Pen line = new(SystemColors.ControlDark);
        (int rows, int columns) = PortableGrid;
        for (int calendar = 0; calendar < PortableCalendarCount; calendar++)
        {
            Rectangle titleBounds = MirrorPortable(GetPortableTitleBounds(calendar));
            if (!themed)
            {
                using SolidBrush titleBack = new(_titleBackColor);
                graphics.FillRectangle(titleBack, titleBounds);
            }

            Draw(GetPortableTitle(calendar), themed ? Font : bold, titleBounds, title);
            if (IsPortableMonthView)
            {
                PaintNames(calendar);
            }

            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    if (GetPortableCell(calendar, row, column) is { } cell)
                    {
                        PaintCell(cell, MirrorPortable(GetPortableCellBounds(calendar, row, column)));
                    }
                }
            }
        }

        PaintButton(next: false);
        PaintButton(next: true);
        if (_showToday)
        {
            PaintFooter();
        }

        void PaintNames(int calendar)
        {
            Rectangle first = MirrorPortable(GetPortableCellBounds(calendar, -1, 0));
            Rectangle last = MirrorPortable(GetPortableCellBounds(calendar, -1, 6));
            Rectangle names = Rectangle.Union(first, last);
            for (int column = 0; column < 7; column++)
            {
                Draw(GetPortableDayName(column), Font, MirrorPortable(GetPortableCellBounds(calendar, -1, column)), text);
            }

            graphics.DrawLine(line, names.Left, names.Bottom - 1, names.Right - 1, names.Bottom - 1);
            if (!_showWeekNumbers)
            {
                return;
            }

            int along = IsMirrored ? names.Right : names.Left - 1;
            graphics.DrawLine(line, along, names.Bottom - 1, along, names.Bottom + 6 * metrics.CellHeight - 1);
            for (int row = 0; row < 6; row++)
            {
                Draw(GetPortableWeekNumber(calendar, row), Font, MirrorPortable(GetPortableCellBounds(calendar, row, -1)), text);
            }
        }

        void PaintCell(in PortableCell cell, Rectangle bounds)
        {
            bool selected = IsPortableMonthView
                ? cell.Start >= _selectionStart.Date && cell.Start <= _selectionEnd.Date
                : cell.Contains(_portableFocus);
            Color color = cell.Side == 0 ? text : trailing;
            if (selected)
            {
                using SolidBrush back = new(Enabled ? SystemColors.Highlight : SystemColors.ControlDark);
                graphics.FillRectangle(back, bounds);
                color = SystemColors.HighlightText;
            }

            if (_showTodayCircle && cell.Contains(PortableToday) && cell.Side == 0)
            {
                using Pen today = new(SystemColors.HotTrack);
                graphics.DrawRectangle(today, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            }

            Font font = IsPortableMonthView && IsPortableBold(cell.Start) ? bold : Font;
            string[] lines = cell.Text.Split('\n');
            int height = lines.Length == 1 ? bounds.Height : Math.Min(metrics.CellHeight, bounds.Height / lines.Length);
            int top = bounds.Y + (bounds.Height - height * lines.Length) / 2;
            foreach (string part in lines)
            {
                Draw(part, font, bounds with { Y = top, Height = height }, color);
                top += height;
            }

            if (selected && Focused && ShowFocusCues && cell.Contains(_portableFocus))
            {
                ControlPaint.DrawFocusRectangle(graphics, bounds);
            }
        }

        void PaintButton(bool next)
        {
            Rectangle button = MirrorPortable(GetPortableButtonBounds(next));
            int size = LogicalToDeviceUnits(4);
            int x = button.X + button.Width / 2;
            int y = button.Y + button.Height / 2;
            int point = next != IsMirrored ? size : -size;
            bool pressed = _portablePress is { } press && press.Direction == (next ? 1 : -1);
            using SolidBrush brush = new(pressed ? SystemColors.HotTrack : title);
            graphics.FillPolygon(brush, [new Point(x + point / 2, y), new Point(x - point / 2, y - size), new Point(x - point / 2, y + size)]);
        }

        void PaintFooter()
        {
            Rectangle footer = GetPortableFooterBounds();
            string today = PortableFooterText;
            int width = MeasurePortableText(today, Font).Width;
            int square = _showTodayCircle ? metrics.CellWidth : 0;
            int left = footer.X + Math.Max(0, (footer.Width - width - square) / 2);
            if (_showTodayCircle)
            {
                Rectangle mark = MirrorPortable(new(left, footer.Y + 2, square - LogicalToDeviceUnits(4), Math.Max(2, footer.Height - 5)));
                using Pen pen = new(SystemColors.HotTrack);
                graphics.DrawRectangle(pen, mark.X, mark.Y, mark.Width - 1, mark.Height - 1);
            }

            Draw(today, Font, MirrorPortable(new(left + square, footer.Y, width + 2, footer.Height)), text);
        }

        void Draw(string value, Font font, Rectangle bounds, Color color)
            => TextRenderer.DrawText(graphics, value, font, bounds, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.NoClipping);
    }

    /// <summary>Selects for the user, from the date that stays to the one that moves.</summary>
    private unsafe void SelectPortable(DateTime anchor, DateTime focus)
    {
        anchor = Clamp(anchor);
        focus = Clamp(focus);
        if ((focus - anchor).Days >= _maxSelectionCount)
        {
            focus = anchor.AddDays(_maxSelectionCount - 1);
        }
        else if ((anchor - focus).Days >= _maxSelectionCount)
        {
            focus = anchor.AddDays(1 - _maxSelectionCount);
        }

        (_portableAnchor, _portableFocus) = (anchor, focus);
        DateTime start = anchor < focus ? anchor : focus;
        DateTime end = anchor < focus ? focus : anchor;
        ShowPortableDate(focus);
        Invalidate();
        if (_selectionStart.Date == start && _selectionEnd.Date == end)
        {
            UpdateDisplayRange();
            return;
        }

        NMSELCHANGE change = new() { stSelStart = (SYSTEMTIME)start, stSelEnd = (SYSTEMTIME)end };
        Message message = Message.Create(Handle, 0, 0, (nint)(&change));
        WmDateChanged(ref message);

        DateTime Clamp(DateTime date) => date < PortableMinimum ? PortableMinimum : date > PortableMaximum ? PortableMaximum : date.Date;
    }

    /// <summary>The user has chosen: MCN_SELECT.</summary>
    private unsafe void CommitPortableSelection()
    {
        NMSELCHANGE change = new() { stSelStart = (SYSTEMTIME)_selectionStart, stSelEnd = (SYSTEMTIME)_selectionEnd };
        Message message = Message.Create(Handle, 0, 0, (nint)(&change));
        WmDateSelected(ref message);
    }

    private static DateTime AddPortableMonths(DateTime date, int months)
    {
        int index = PortableMonthIndex(date) + months;
        if (index is < 12 or >= 120000)
        {
            return months < 0 ? DateTime.MinValue : DateTime.MaxValue.Date;
        }

        return date.AddMonths(months);
    }

    /// <summary>Shows other months, or years; the selection moves with them, as in comctl32.</summary>
    private void ScrollPortable(int units)
    {
        int before = PortableUnit(_portableMonth);
        SetPortableUnit(before + units);
        int months = (PortableUnit(_portableMonth) - before) * PortableUnitMonths;
        if (months == 0)
        {
            return;
        }

        int days = (_portableFocus - _portableAnchor).Days;
        DateTime anchor = AddPortableMonths(_portableAnchor, months);
        SelectPortable(anchor, days == 0 ? anchor : anchor.AddDays(days));
    }

    private void PressPortableButton(int direction)
        => ScrollPortable(direction * (!IsPortableMonthView ? 1 : _scrollChange > 0 ? _scrollChange : PortableCalendarCount));

    private void SetPortableView(MONTH_CALDENDAR_MESSAGES_VIEW view)
    {
        if (view == _mcCurView || view is < MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_MONTH or > MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_CENTURY)
        {
            return;
        }

        (_mcOldView, _mcCurView) = (_mcCurView, view);
        SetPortableUnit(PortableUnit(_portableMonth));
        ShowPortableDate(_portableFocus);
        Invalidate();
        OnCalendarViewChanged(EventArgs.Empty);
        AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
        if (IsHandleCreated)
        {
            UpdateDisplayRange();
        }
    }

    private void ZoomPortable(int direction) => SetPortableView((MONTH_CALDENDAR_MESSAGES_VIEW)((int)_mcCurView + direction));

    /// <summary>Goes to the period of a cell of the other views and shows it larger.</summary>
    private void OpenPortableCell(in PortableCell cell)
    {
        DateTime date = AddPortableMonths(_portableFocus,
            (PortableMonthIndex(cell.Start) / PortableCellMonths - PortableMonthIndex(_portableFocus) / PortableCellMonths) * PortableCellMonths);
        SelectPortable(date, date);
        ZoomPortable(-1);
    }

    /// <summary>The parts below a part of the calendar, as UI Automation finds them.</summary>
    private static IEnumerable<AccessibleObject> GetPortableChildren(AccessibleObject parent)
    {
        for (IRawElementProviderFragment.Interface? child = parent.FragmentNavigate(NavigateDirection.NavigateDirection_FirstChild);
            child is AccessibleObject part;
            child = part.FragmentNavigate(NavigateDirection.NavigateDirection_NextSibling))
        {
            yield return part;
        }
    }

    /// <summary>What a click with the mouse does, for assistive technology.</summary>
    internal unsafe void ClickPortable(Point point)
    {
        if (!Enabled || !IsHandleCreated)
        {
            return;
        }

        if (PressPortablePoint(point, extend: false, out _))
        {
            CommitPortableSelection();
        }
    }

    /// <summary>Returns true when a date was selected, which the release of the button commits.</summary>
    private unsafe bool PressPortablePoint(Point point, bool extend, out int direction)
    {
        direction = 0;
        MCHITTESTINFO hit = new() { cbSize = (uint)sizeof(MCHITTESTINFO), pt = point };
        HitTestPortable(ref hit);
        switch (hit.uHit)
        {
            case MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEBTNPREV:
            case MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEBTNNEXT:
                direction = hit.uHit == MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEBTNNEXT ? 1 : -1;
                PressPortableButton(direction);
                return false;
            case MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEBK:
            case MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEMONTH:
            case MCHITTESTINFO_HIT_FLAGS.MCHT_TITLEYEAR:
                ZoomPortable(1);
                return false;
            case MCHITTESTINFO_HIT_FLAGS.MCHT_TODAYLINK:
                SetPortableView(MONTH_CALDENDAR_MESSAGES_VIEW.MCMV_MONTH);
                SelectPortable(PortableToday, PortableToday);
                return true;
            case MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDATE:
            case MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDATENEXT:
            case MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDATEPREV:
                if (GetPortableCell(hit.iOffset, hit.iRow, hit.iCol) is not { } cell)
                {
                    return false;
                }

                if (!IsPortableMonthView)
                {
                    OpenPortableCell(cell);
                    return false;
                }

                SelectPortable(extend ? _portableAnchor : cell.Start, cell.Start);
                return true;
            default:
                return false;
        }
    }

    internal override bool ProcessPortableMouseDownDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (e.Button != MouseButtons.Left || !Enabled)
        {
            return context.IsCurrent;
        }

        EndPortablePress();
        bool selecting = PressPortablePoint(e.Location, (ModifierKeys & Keys.Shift) != 0, out int direction);

        // The handlers may have ended the press.
        if (context.IsCurrentPress && (selecting || direction != 0))
        {
            _portablePress = new(context, direction);
            Invalidate();
            if (direction != 0)
            {
                RepeatPortablePress(_portablePress, first: true);
            }
        }

        return context.IsCurrent;
    }

    private bool IsCurrentPortablePress(PortableCalendarPress press) => ReferenceEquals(_portablePress, press) && press.Dispatch.IsCurrentPress;

    private void RepeatPortablePress(PortableCalendarPress press, bool first)
    {
        press.Timer?.Dispose();
        press.Timer = LibrePlatform.Current.Timers.Start(
            TimeSpan.FromMilliseconds(first ? 500 : 150),
            repeating: false,
            () =>
            {
                if (!IsCurrentPortablePress(press))
                {
                    return;
                }

                PressPortableButton(press.Direction);
                if (IsCurrentPortablePress(press))
                {
                    RepeatPortablePress(press, first: false);
                }
            });
    }

    internal override unsafe bool ProcessPortableMouseMoveDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (_portablePress is not { Direction: 0 } press)
        {
            return context.IsCurrent;
        }

        if (!IsCurrentPortablePress(press))
        {
            EndPortablePress();
            return context.IsCurrent;
        }

        MCHITTESTINFO hit = new() { cbSize = (uint)sizeof(MCHITTESTINFO), pt = e.Location };
        HitTestPortable(ref hit);

        // Only the dates of the months that are shown: another one would scroll with every movement.
        if (IsPortableMonthView && hit.uHit == MCHITTESTINFO_HIT_FLAGS.MCHT_CALENDARDATE
            && GetPortableCell(hit.iOffset, hit.iRow, hit.iCol) is { } cell && cell.Start != _portableFocus)
        {
            SelectPortable(_portableAnchor, cell.Start);
        }

        return context.IsCurrent;
    }

    internal override void InvokePortableMouseUp(MouseEventArgs e, bool? nativeDoubleClick,
        bool nativeClickEligible, Func<bool>? isCurrentRelease)
    {
        if (e.Button == MouseButtons.Left && _portablePress is { } press)
        {
            EndPortablePress();
            if (press.Direction == 0)
            {
                CommitPortableSelection();
            }
        }

        if (!IsDisposed)
        {
            base.InvokePortableMouseUp(e, nativeDoubleClick, nativeClickEligible, isCurrentRelease);
        }
    }

    private void EndPortablePress()
    {
        if (_portablePress is { } press)
        {
            _portablePress = null;
            press.Timer?.Dispose();
            press.Timer = null;
            Invalidate();
        }
    }

    internal override void OnPortableCaptureReplaced() => EndPortablePress();

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        EndPortablePress();
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        EndPortablePress();
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    internal override bool ProcessPortableDefaultKeyMessage(ref Message message)
    {
        if (!Enabled || message.MsgInternal != PInvokeCore.WM_KEYDOWN)
        {
            return false;
        }

        Keys key = (Keys)(int)message.WParamInternal;
        bool control = (ModifierKeys & Keys.Control) != 0;
        DateTime date = _portableFocus;
        if (control && key is Keys.Up or Keys.Down)
        {
            ZoomPortable(key == Keys.Up ? 1 : -1);
            return true;
        }

        if (key == Keys.Enter && !IsPortableMonthView)
        {
            ZoomPortable(-1);
            return true;
        }

        int right = IsMirrored ? -1 : 1;
        int row = PortableGrid.Columns;
        DateTime? next = key switch
        {
            Keys.Left => Move(-right),
            Keys.Right => Move(right),
            Keys.Up => Move(-row),
            Keys.Down => Move(row),
            Keys.PageUp => AddPortableMonths(date, -PortableUnitMonths),
            Keys.PageDown => AddPortableMonths(date, PortableUnitMonths),
            Keys.Home => InUnit(0),
            Keys.End => InUnit(1),
            _ => null,
        };

        if (next is { } focus)
        {
            bool extend = IsPortableMonthView && (ModifierKeys & Keys.Shift) != 0;
            SelectPortable(extend ? _portableAnchor : focus, focus);
            return true;
        }

        return false;

        DateTime Move(int cells) => IsPortableMonthView ? date.AddDays(cells) : AddPortableMonths(date, cells * PortableCellMonths);

        // The first and the last cell of the month, or of the years.
        DateTime InUnit(int end)
        {
            int months = PortableUnitMonths;
            int index = (PortableUnit(date) + end) * months;
            return IsPortableMonthView
                ? end == 0 ? PortableMonthStart(index) : PortableMonthEnd(index)
                : AddPortableMonths(date, index - end * PortableCellMonths - PortableMonthIndex(date) / PortableCellMonths * PortableCellMonths);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs { Handled: true } || !Enabled)
        {
            return;
        }

        _portableWheel += e.Delta;
        int notches = _portableWheel / SystemInformation.MouseWheelScrollDelta;
        if (notches != 0)
        {
            _portableWheel -= notches * SystemInformation.MouseWheelScrollDelta;
            ScrollPortable(-notches);
        }
    }

    // The wheel of backends that report lines or points: three lines are a notch, which scrolls by one month.
    internal override PortableScrollFrame? CapturePortableScrollFrame(in LibreNativeScrollMetadata scroll,
        in PortablePointerDispatchContext dispatch)
        => dispatch.IsCurrent && Enabled && (scroll.Y != 0 || scroll.X == 0) ? new PortableCalendarFrame(0, Font.Height) : null;

    private sealed class PortableCalendarFrame(int months, int line) : PortableScrollFrame
    {
        internal int Months => months;

        internal override bool Matches(PortableScrollFrame previous) => previous is PortableCalendarFrame frame && frame.Line == Line;

        private int Line => line;

        internal override PortableScrollPlan Plan(in LibreNativeScrollMetadata scroll, double x, double y)
        {
            const int Middle = -100_000;
            double lines = scroll.Unit == LibreNativeScrollUnit.Points ? scroll.Y * scroll.PointScale / line : scroll.Y;
            (int position, double tail) = AccumulatePortableScroll(Middle, 2 * Middle, lines / 3, y);
            return new PortableCalendarPlan(new(Middle - position, line), tail);
        }
    }

    private sealed class PortableCalendarPlan(PortableCalendarFrame frame, double y) : PortableScrollPlan(frame, 0, y)
    {
        internal override bool Apply(Control consumer, in PortablePointerDispatchContext dispatch)
        {
            if (!dispatch.IsCurrent)
            {
                return false;
            }

            if (frame.Months != 0)
            {
                ((MonthCalendar)consumer).ScrollPortable(frame.Months);
            }

            return dispatch.IsCurrent;
        }
    }
}
#endif
