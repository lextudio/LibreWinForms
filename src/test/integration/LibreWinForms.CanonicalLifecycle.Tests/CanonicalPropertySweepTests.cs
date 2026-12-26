// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    /// <summary>
    ///  Every property that the designer offers can be set on a shown control, which then paints, without a call into Windows.
    /// </summary>
    [Fact]
    public void PropertiesOfShownControlsNeedNoNativeCall()
    {
        // The text service of the new process has rich text, which RichTextBox needs.
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        SweepProperties();
    }

    [Fact]
    public void PropertiesOfShownControlsNeedNoNativeCallWithVisualStyles()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        Application.EnableVisualStyles();
        SweepProperties();
    }

    private static void SweepProperties()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        List<string> failures = [];

        // These do not run on their own in Microsoft's library either: the types that .NET removed, and the parts
        // of a DataGridView.
        foreach (Type type in typeof(Control).Assembly.GetExportedTypes()
            .Where(type => type.IsSubclassOf(typeof(Control)) && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) is not null)
            .Where(type => type.GetCustomAttribute<ObsoleteAttribute>() is null && !typeof(IDataGridViewEditingControl).IsAssignableFrom(type))
            .OrderBy(type => type.Name))
        {
            SweepProperties(type, failures);
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void SweepProperties(Type type, List<string> failures)
    {
        foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(type))
        {
            if (property.IsReadOnly || !property.IsBrowsable || property.Name is "Visible" or "WindowState")
            {
                continue;
            }

            Form? form = null;
            using Bitmap bitmap = new(300, 300);
            try
            {
                Control control = (Control)Activator.CreateInstance(type)!;
                form = control as Form;
                if (form is null)
                {
                    form = new Form();
                    if (control is TabPage page)
                    {
                        TabControl tabs = new();
                        tabs.TabPages.Add(page);
                        form.Controls.Add(tabs);
                    }
                    else if (control is not ToolStripDropDown)
                    {
                        Fill(control);
                        form.Controls.Add(control);
                    }
                }

                form.ShowIcon = false;
                form.Show();
                (control as ToolStripDropDown)?.Show(form, Point.Empty);
                foreach (object? value in GetSweepValues(property, control))
                {
                    try
                    {
                        property.SetValue(control, value);
                    }
                    catch (Exception exception) when (!IsNativeCall(exception))
                    {
                        // A value that the property does not take.
                        continue;
                    }

                    if (!form.IsDisposed)
                    {
                        form.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
                        if (control is ToolStripDropDown { IsDisposed: false })
                        {
                            control.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                Exception inner = exception;
                while (inner is TargetInvocationException { InnerException: { } next })
                {
                    inner = next;
                }

                string at = inner.StackTrace?.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Contains(" System.Windows.Forms.", StringComparison.Ordinal)
                    && !line.Contains("NativeMethods", StringComparison.Ordinal)) ?? "";
                int end = at.IndexOf('(', StringComparison.Ordinal);
                failures.Add($"{type.Name}.{property.Name}: {inner.GetType().Name} {inner.Message.Split('\n')[0].Split(" or one of")[0]} {(end < 0 ? at : at[..end])}");
            }
            finally
            {
                form?.Dispose();
            }
        }
    }

    private static bool IsNativeCall(Exception exception) => exception switch
    {
        TargetInvocationException { InnerException: { } inner } => IsNativeCall(inner),
        EntryPointNotFoundException or DllNotFoundException or PlatformNotSupportedException => true,
        _ => false,
    };

    private static IEnumerable<object?> GetSweepValues(PropertyDescriptor property, Control control)
    {
        object? old = property.GetValue(control);
        Type type = property.PropertyType;
        if (type == typeof(bool))
        {
            yield return old is false;
        }
        else if (type.IsEnum)
        {
            // Some have more than sixty, such as the accessible roles.
            foreach (object value in Enum.GetValues(type).Cast<object>().Take(12))
            {
                yield return value;
            }
        }
        else if (type == typeof(int))
        {
            yield return (int)old! + 1;
            yield return (int)old! + 20;
        }
        else if (type == typeof(Color))
        {
            yield return Color.Olive;
        }
        else if (type == typeof(string))
        {
            yield return "text";
        }
        else if (type == typeof(Font))
        {
            yield return new Font(control.Font.FontFamily, 14);
        }
        else if (type == typeof(Size))
        {
            yield return new Size(90, 40);
        }
        else if (type == typeof(Point))
        {
            yield return new Point(7, 9);
        }
        else if (type == typeof(Padding))
        {
            yield return new Padding(3);
        }
        else if (type == typeof(Cursor))
        {
            yield return Cursors.Hand;
        }
        else if (type == typeof(DateTime))
        {
            yield return new DateTime(2020, 5, 4);
        }
        else if (type == typeof(decimal))
        {
            yield return (decimal)old! + 1;
        }
        else if (type.IsAssignableFrom(typeof(Bitmap)))
        {
            yield return new Bitmap(16, 16);
        }
        else if (type == typeof(ImageList))
        {
            ImageList list = new();
            list.Images.Add(new Bitmap(16, 16));
            yield return list;
        }
        else if (type == typeof(ContextMenuStrip))
        {
            yield return new ContextMenuStrip();
        }

        yield return old;
    }
}
