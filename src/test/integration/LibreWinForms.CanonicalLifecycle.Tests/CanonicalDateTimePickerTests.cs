// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using LibreWinForms.Platform;
using LibreWinForms.ProGPU;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PortableDateTimePicker_ShowsItsFormats()
    {
        RunDateTimePicker(static _ => { }, (_, _, picker) =>
        {
            Assert.Equal("Saturday, December 26, 2026", picker.Text);
            picker.Format = DateTimePickerFormat.Short;
            Assert.Equal("12/26/2026", picker.Text);
            picker.Format = DateTimePickerFormat.Time;
            Assert.Equal("3:04:05 PM", picker.Text.Replace('\u202f', ' '));
            picker.Format = DateTimePickerFormat.Custom;
            Assert.Equal("12/26/2026", picker.Text);
            picker.CustomFormat = "yyyy-MM-dd'T'HH:mm 'o''clock' ddd MMM y";
            Assert.Equal("2026-12-26T15:04 o'clock Sat Dec 26", picker.Text);

            int texts = 0;
            picker.TextChanged += (_, _) => texts++;
            picker.Value = new(2026, 2, 3, 4, 5, 6);
            Assert.Equal("2026-02-03T04:05 o'clock Tue Feb 26", picker.Text);
            Assert.Equal(1, texts);
        });
    }

    [Fact]
    public void PortableDateTimePicker_KeysEditItsParts()
    {
        RunDateTimePicker(static picker => (picker.Format, picker.CustomFormat) = (DateTimePickerFormat.Custom, "MM/dd/yyyy h:mm tt"), (platform, _, picker) =>
        {
            int changes = 0;
            picker.ValueChanged += (_, _) => changes++;
            Press(LibreKey.Up, "01/26/2026 3:04 PM");
            Press(LibreKey.Down, "12/26/2026 3:04 PM");
            Type("2", "02/26/2026 3:04 PM");
            Press(LibreKey.Right, "02/26/2026 3:04 PM");
            Press(LibreKey.End, "02/28/2026 3:04 PM");
            Press(LibreKey.Up, "02/01/2026 3:04 PM");
            Type("1", "02/1/2026 3:04 PM");
            Type("5", "02/15/2026 3:04 PM");
            Type("/", "02/15/2026 3:04 PM");
            Type("28", "02/15/28 3:04 PM");
            Press(LibreKey.Right, "02/15/2028 3:04 PM");
            Type("11", "02/15/2028 11:04 PM");
            Type(":", "02/15/2028 11:04 PM");
            Type("7", "02/15/2028 11:07 PM");
            Press(LibreKey.Right, "02/15/2028 11:07 PM");
            Type("a", "02/15/2028 11:07 AM");
            Press(LibreKey.Up, "02/15/2028 11:07 PM");

            // To the first part again; a month without the day takes its last one.
            Press(LibreKey.Right, "02/15/2028 11:07 PM");
            Type("3", "03/15/2028 11:07 PM");
            picker.Value = new(2028, 3, 31);
            changes = 0;
            Type("4", "04/30/2028 12:00 AM");
            Assert.Equal(1, changes);
            picker.MaxDate = new(2028, 5, 1);
            Press(LibreKey.End, "05/01/2028 12:00 AM");

            void Press(LibreKey key, string expected)
            {
                platform.SendInput(LibreInputEventKind.KeyDown, key: key);
                platform.SendInput(LibreInputEventKind.KeyUp, key: key);
                Assert.Equal(expected, picker.Text);
            }

            void Type(string text, string expected)
            {
                platform.SendInput(LibreInputEventKind.TextInput, text: text);
                Assert.Equal(expected, picker.Text);
            }
        });
    }

    [Fact]
    public void PortableDateTimePicker_ChecksAndSpins()
    {
        RunDateTimePicker(static picker => (picker.ShowCheckBox, picker.ShowUpDown, picker.Format) = (true, true, DateTimePickerFormat.Short), (platform, form, picker) =>
        {
            int changes = 0;
            picker.ValueChanged += (_, _) => changes++;
            Point check = new(8, picker.Height / 2);
            Click(check);
            Assert.False(picker.Checked);
            Click(new(picker.Width - 6, 5));
            Assert.Equal(new DateTime(2026, 12, 26, 15, 4, 5), picker.Value);
            Click(check);
            Assert.True(picker.Checked);
            Assert.Equal(2, changes);
            picker.Checked = false;
            Assert.False(picker.Checked);
            picker.Checked = true;

            SendCalendar(platform, form, picker, LibreInputEventKind.PointerDown, new(picker.Width - 6, 5));
            Assert.Equal(1, picker.Value.Month);
            platform.FireTimer();
            Assert.Equal(2, picker.Value.Month);
            SendCalendar(platform, form, picker, LibreInputEventKind.PointerUp, new(picker.Width - 6, 5));
            Click(new(picker.Width - 6, picker.Height - 5));
            Assert.Equal(1, picker.Value.Month);

            void Click(Point point)
            {
                SendCalendar(platform, form, picker, LibreInputEventKind.PointerDown, point);
                SendCalendar(platform, form, picker, LibreInputEventKind.PointerUp, point);
            }
        });
    }

    [Fact]
    public void PortableDateTimePicker_CalendarSetsTheDateAndEscapeRestoresIt()
    {
        RunDateTimePicker(static _ => { }, (platform, form, picker) =>
        {
            List<string> events = [];
            picker.DropDown += (_, _) => events.Add("open");
            picker.CloseUp += (_, _) => events.Add("close");
            picker.ValueChanged += (_, _) => events.Add($"{picker.Value:MM-dd HH:mm}");
            Toggle();
            Assert.NotNull(OpenCalendar(picker));
            Toggle();
            Assert.Null(OpenCalendar(picker));
            Assert.Equal(["open", "close"], events);

            events.Clear();
            Toggle();
            SendDropdownKey(platform, form, LibreKey.Right);
            SendDropdownKey(platform, form, LibreKey.Escape);
            Assert.Null(OpenCalendar(picker));
            Assert.Equal(["open", "12-27 15:04", "12-26 15:04", "close"], events);

            events.Clear();
            Toggle();
            MonthCalendar calendar = OpenCalendar(picker)!;
            Point day = calendar.PointToScreen(FindDate(calendar, new(2026, 12, 9)));
            platform.SendControlInput(calendar.TopLevelControl!, PointerAt(LibreInputEventKind.PointerDown, calendar.TopLevelControl!, day));
            platform.SendControlInput(calendar.TopLevelControl!, PointerAt(LibreInputEventKind.PointerUp, calendar.TopLevelControl!, day));
            Assert.Null(OpenCalendar(picker));
            Assert.Equal(["open", "12-09 15:04", "close"], events);
            Assert.True(picker.Focused);

            // The control may go while the calendar is open.
            Toggle();
            picker.Enabled = false;
            Assert.Null(OpenCalendar(picker));
            picker.Enabled = true;
            Toggle();
            picker.Dispose();
            Assert.Null(OpenCalendar(picker));

            void Toggle()
            {
                Point button = new(picker.Width - 6, picker.Height / 2);
                SendCalendar(platform, form, picker, LibreInputEventKind.PointerDown, button);
                SendCalendar(platform, form, picker, LibreInputEventKind.PointerUp, button);
            }
        });

        static LibreInputEvent PointerAt(LibreInputEventKind kind, Control root, Point screen)
        {
            Point client = root.PointToClient(screen);
            return new(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null, new LibrePoint(client.X, client.Y), default, LibrePointerButton.Primary);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void PortableDateTimePicker_Paints(bool upDown, bool rightToLeft)
    {
        RunDateTimePicker(picker =>
        {
            (picker.ShowUpDown, picker.ShowCheckBox) = (upDown, true);
            picker.RightToLeft = rightToLeft ? RightToLeft.Yes : RightToLeft.No;
        }, (_, _, picker) =>
        {
            HashSet<string> pictures = [];
            foreach (bool enabled in new[] { true, false })
            {
                picker.Enabled = enabled;
                using Bitmap bitmap = new(picker.Width, picker.Height);
                picker.DrawToBitmap(bitmap, new(Point.Empty, picker.Size));
                pictures.Add(Picture(bitmap));
            }

            Assert.Equal(2, pictures.Count);
        });
    }

    private static MonthCalendar? OpenCalendar(DateTimePicker picker) => (MonthCalendar?)typeof(DateTimePicker)
        .GetProperty("PortableOpenCalendar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(picker);

    private static void RunDateTimePicker(Action<DateTimePicker> set, Action<HeadlessPlatform, Form, DateTimePicker> action)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        platform.ActualTextRenderer = new ProGpuTextRendererService();
        Application.EnableVisualStyles();
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            using Form form = new() { ClientSize = new Size(500, 420), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
            using DateTimePicker picker = new() { Location = new Point(10, 10), Width = 300, Value = new(2026, 12, 26, 15, 4, 5) };
            set(picker);
            form.Controls.Add(picker);
            form.Show();
            platform.SendInput(LibreInputEventKind.FocusGained);
            picker.Focus();
            action(platform, form, picker);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            platform.ActualTextRenderer = null;
        }
    }
}
