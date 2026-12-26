// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;
using LibreWinForms.Platform;
using LibreWinForms.ProGPU;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PortableMonthCalendar_SelectsWithTheMouse()
    {
        RunMonthCalendar(static _ => { }, (platform, form, calendar) =>
        {
            List<string> events = [];
            calendar.DateChanged += (_, e) => events.Add($"changed {e.Start:MM-dd} {e.End:MM-dd}");
            calendar.DateSelected += (_, e) => events.Add($"selected {e.Start:MM-dd} {e.End:MM-dd}");

            // December 2026 begins on a Tuesday, and the culture of the test with a Sunday.
            Assert.Equal((new DateTime(2026, 11, 29), new DateTime(2027, 1, 9)), Range(calendar.GetDisplayRange(visible: false)));
            Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2026, 12, 31)), Range(calendar.GetDisplayRange(visible: true)));
            Send(LibreInputEventKind.PointerDown, new(2026, 12, 9));
            Assert.True(calendar.Focused);
            Send(LibreInputEventKind.PointerMove, new(2026, 12, 11));
            Send(LibreInputEventKind.PointerMove, new(2026, 12, 31));
            Send(LibreInputEventKind.PointerUp, new(2026, 12, 31));
            Assert.Equal(["changed 12-09 12-09", "changed 12-09 12-11", "changed 12-09 12-15", "selected 12-09 12-15"], events);

            // A day of the next month goes there.
            events.Clear();
            Point january = FindArea(calendar, MonthCalendar.HitArea.NextMonthDate);
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerDown, january);
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerUp, january);
            Assert.Equal(new DateTime(2027, 1, 1), calendar.SelectionStart);
            Assert.Equal(new DateTime(2027, 1, 1), calendar.GetDisplayRange(visible: true).Start);
            Assert.Equal(["changed 01-01 01-01", "selected 01-01 01-01"], events);

            void Send(LibreInputEventKind kind, DateTime date) => SendCalendar(platform, form, calendar, kind, FindDate(calendar, date));
        });
    }

    [Fact]
    public void PortableMonthCalendar_ButtonsScrollAndRepeat()
    {
        RunMonthCalendar(static calendar => calendar.MaxDate = new(2027, 3, 10), (platform, form, calendar) =>
        {
            int ranges = 0;
            calendar.DateChanged += (_, _) => ranges++;
            Point next = FindArea(calendar, MonthCalendar.HitArea.NextMonthButton);
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerDown, next);
            Assert.Equal(new DateTime(2027, 1, 26), calendar.SelectionStart);
            platform.FireTimer();
            Assert.Equal(new DateTime(2027, 2, 26), calendar.SelectionStart);
            platform.FireTimer();
            Assert.Equal(new DateTime(2027, 3, 10), calendar.SelectionStart);
            platform.FireTimer();
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerUp, next);
            Assert.Equal(new DateTime(2027, 3, 10), calendar.SelectionStart);
            Assert.Equal(3, ranges);

            Point previous = FindArea(calendar, MonthCalendar.HitArea.PrevMonthButton);
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerDown, previous);
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerUp, previous);
            Assert.Equal(new DateTime(2027, 2, 10), calendar.SelectionStart);

            Point today = FindArea(calendar, MonthCalendar.HitArea.TodayLink);
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerDown, today);
            SendCalendar(platform, form, calendar, LibreInputEventKind.PointerUp, today);
            Assert.Equal(new DateTime(2026, 12, 24), calendar.SelectionStart);
        });
    }

    [Fact]
    public void PortableMonthCalendar_KeysMoveExtendAndZoom()
    {
        RunMonthCalendar(static _ => { }, (platform, _, calendar) =>
        {
            Press(LibreKey.Right, new(2026, 12, 27));
            Press(LibreKey.Down, new(2027, 1, 3));
            Press(LibreKey.Left, new(2027, 1, 2));
            Press(LibreKey.Up, new(2026, 12, 26));
            Press(LibreKey.PageDown, new(2027, 1, 26));
            Press(LibreKey.PageUp, new(2026, 12, 26));
            Press(LibreKey.End, new(2026, 12, 31));
            Press(LibreKey.Home, new(2026, 12, 1));

            Press(LibreKey.Down, new(2026, 12, 1), LibreInputModifiers.Shift);
            Assert.Equal(new DateTime(2026, 12, 7), calendar.SelectionEnd);
            Press(LibreKey.Home, new(2026, 12, 1));

            // Control and the arrow up shows a year, the arrows then go from month to month.
            Press(LibreKey.Up, new(2026, 12, 1), LibreInputModifiers.Control);
            Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)), Range(calendar.GetDisplayRange(visible: true)));
            Press(LibreKey.Up, new(2026, 8, 1));
            Press(LibreKey.Up, new(2026, 8, 1), LibreInputModifiers.Control);
            Assert.Equal((new DateTime(2020, 1, 1), new DateTime(2029, 12, 31)), Range(calendar.GetDisplayRange(visible: true)));
            Press(LibreKey.Right, new(2027, 8, 1));
            Press(LibreKey.Enter, new(2027, 8, 1));
            Press(LibreKey.Enter, new(2027, 8, 1));
            Assert.Equal((new DateTime(2027, 8, 1), new DateTime(2027, 8, 31)), Range(calendar.GetDisplayRange(visible: true)));

            void Press(LibreKey key, DateTime expected, LibreInputModifiers modifiers = LibreInputModifiers.None)
            {
                platform.SendInput(LibreInputEventKind.KeyDown, key: key, modifiers: modifiers);
                platform.SendInput(LibreInputEventKind.KeyUp, key: key, modifiers: modifiers);
                Assert.Equal(expected, calendar.SelectionStart);
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PortableMonthCalendar_PaintsEveryView(bool visualStyles, bool rightToLeft)
    {
        RunMonthCalendar(calendar =>
        {
            calendar.ShowWeekNumbers = true;
            calendar.CalendarDimensions = new(2, 1);
            calendar.BoldedDates = [new(2026, 12, 14)];
            calendar.RightToLeftLayout = rightToLeft;
            calendar.RightToLeft = rightToLeft ? RightToLeft.Yes : RightToLeft.No;
        }, (platform, form, calendar) =>
        {
            Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2027, 1, 31)), Range(calendar.GetDisplayRange(visible: true)));
            Assert.Equal(calendar.PreferredSize, calendar.Size);
            Point first = FindDate(calendar, new(2026, 12, 1));
            Point later = FindDate(calendar, new(2027, 1, 1));
            Assert.Equal(rightToLeft, later.X < first.X);
            FindArea(calendar, MonthCalendar.HitArea.WeekNumbers);

            Point title = FindArea(calendar, MonthCalendar.HitArea.TitleMonth);
            HashSet<string> pictures = [];
            for (int view = 0; view < 4; view++)
            {
                using Bitmap bitmap = new(calendar.Width, calendar.Height);
                calendar.DrawToBitmap(bitmap, new(Point.Empty, calendar.Size));
                pictures.Add(Picture(bitmap));
                SendCalendar(platform, form, calendar, LibreInputEventKind.PointerDown, title);
                SendCalendar(platform, form, calendar, LibreInputEventKind.PointerUp, title);
            }

            Assert.Equal(4, pictures.Count);
        }, visualStyles);
    }

    [Fact]
    public void PortableMonthCalendar_KeepsItsPropertiesAndDescribesItsParts()
    {
        RunMonthCalendar(static _ => { }, (_, _, calendar) =>
        {
            AccessibleObject accessible = calendar.AccessibilityObject;
            Assert.Equal(AccessibleRole.Table, accessible.Role);

            // The buttons, one calendar and the link to today.
            Assert.Equal(4, accessible.GetChildCount());
            accessible.GetChild(1)!.DoDefaultAction();
            Assert.Equal(new DateTime(2027, 1, 26), calendar.SelectionStart);
            accessible.GetChild(3)!.DoDefaultAction();
            Assert.Equal(new DateTime(2026, 12, 24), calendar.SelectionStart);

            calendar.MaxSelectionCount = 40;
            calendar.SetSelectionRange(new(2026, 5, 3), new(2026, 6, 5));
            Assert.Equal(new DateTime(2026, 6, 5), calendar.SelectionEnd);
            calendar.FirstDayOfWeek = Day.Monday;
            Assert.Equal(DayOfWeek.Monday, calendar.GetDisplayRange(visible: false).Start.DayOfWeek);
            calendar.FirstDayOfWeek = Day.Default;
            calendar.AddMonthlyBoldedDate(new(2026, 6, 5));
            calendar.UpdateBoldedDates();
            using Font font = new(calendar.Font.FontFamily, calendar.Font.Size * 2);
            int width = calendar.Width;
            calendar.Font = font;
            Assert.True(calendar.Width > width);
            calendar.MinDate = new(2026, 6, 4);
            Assert.Equal(new DateTime(2026, 6, 4), calendar.SelectionStart);
            calendar.ShowToday = false;
            calendar.ScrollChange = 2;
        });
    }

    private static (DateTime, DateTime) Range(SelectionRange range) => (range.Start, range.End);

    private static Point FindDate(MonthCalendar calendar, DateTime date)
        => FindPoint(calendar, hit => hit.HitArea == MonthCalendar.HitArea.Date && hit.Time.Date == date);

    private static string Picture(Bitmap bitmap)
    {
        using MemoryStream stream = new();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream.ToArray()));
    }

    private static Point FindArea(MonthCalendar calendar, MonthCalendar.HitArea area) => FindPoint(calendar, hit => hit.HitArea == area);

    private static Point FindPoint(MonthCalendar calendar, Func<MonthCalendar.HitTestInfo, bool> match)
    {
        for (int y = 3; y < calendar.Height; y += 4)
        {
            for (int x = 3; x < calendar.Width; x += 4)
            {
                if (match(calendar.HitTest(x, y)))
                {
                    return new(x, y);
                }
            }
        }

        throw new InvalidOperationException("The calendar does not show it.");
    }

    private static void SendCalendar(HeadlessPlatform platform, Form form, Control control, LibreInputEventKind kind, Point point)
    {
        Point client = form.PointToClient(control.PointToScreen(point));
        platform.SendControlInput(form, new LibreInputEvent(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null,
            new LibrePoint(client.X, client.Y), default, LibrePointerButton.Primary));
    }

    private static void RunMonthCalendar(Action<MonthCalendar> set, Action<HeadlessPlatform, Form, MonthCalendar> action, bool visualStyles = true)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        platform.ActualTextRenderer = new ProGpuTextRendererService();
        Application.EnableVisualStyles();
        VisualStyleState styles = Application.VisualStyleState;
        Application.VisualStyleState = visualStyles ? VisualStyleState.ClientAndNonClientAreasEnabled : VisualStyleState.NoneEnabled;
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            using Form form = new() { ClientSize = new Size(760, 420), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
            using MonthCalendar calendar = new() { Location = new Point(10, 10), TodayDate = new(2026, 12, 24) };
            calendar.SetDate(new(2026, 12, 26));
            set(calendar);
            form.Controls.Add(calendar);
            form.Show();
            platform.SendInput(LibreInputEventKind.FocusGained);
            calendar.Focus();
            action(platform, form, calendar);
        }
        finally
        {
            Application.VisualStyleState = styles;
            CultureInfo.CurrentCulture = culture;
            platform.ActualTextRenderer = null;
        }
    }
}
