// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection.Metadata;
using System.Runtime.InteropServices;
using LibreWinForms.Platform;

namespace System.Windows.Forms;

public static partial class Clipboard
{
    private static DataObject? GetPortableDataObject()
        => LibrePlatform.Current.Clipboard.GetData() is { } transfer ? ToDataObject(transfer) : null;

    internal static DataObject ToDataObject(ILibreDataTransfer transfer) => transfer switch
    {
        PortableClipboardDataTransfer owned => owned.DataObject,
        _ => new DataObject(new PortableSystemDataObject(transfer)),
    };

    /// <summary>What this process copies or drags: the data object, and the forms other programs understand.</summary>
    internal sealed class PortableClipboardDataTransfer(DataObject dataObject) : ILibreDataTransfer
    {
        internal DataObject DataObject { get; } = dataObject;

        public IReadOnlyList<string> Formats => DataObject.GetFormats(autoConvert: false);

        public bool Contains(string format, bool autoConvert)
            => DataObject.GetDataPresent(format, autoConvert);

        public object? GetData(string format, bool autoConvert)
        {
            try
            {
#pragma warning disable WFDEV005 // The typed platform boundary preserves arbitrary IDataObject payloads.
                return DataObject.GetData(format, autoConvert) switch
#pragma warning restore WFDEV005
                {
                    Image image => EncodePng(image),
                    Stream stream => ReadAll(stream),
                    StringCollection files => files.Cast<string>().ToArray(),
                    var other => other,
                };
            }
            catch (Exception exception) when (!exception.IsCriticalException())
            {
                // A form the data says it has but cannot give is not offered to others. The object itself still is.
                return null;
            }
        }

        private static byte[] EncodePng(Image image)
        {
            using MemoryStream stream = new();
            image.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }

        private static byte[]? ReadAll(Stream stream)
        {
            if (!stream.CanSeek)
            {
                return null;
            }

            long position = stream.Position;
            try
            {
                stream.Position = 0;
                using MemoryStream result = new();
                stream.CopyTo(result);
                return result.ToArray();
            }
            finally
            {
                stream.Position = position;
            }
        }
    }

    /// <summary>What another program copied or drags. Each format is fetched when it is asked for.</summary>
    private sealed class PortableSystemDataObject(ILibreDataTransfer transfer) : ITypedDataObject
    {
        public string[] GetFormats() => [.. transfer.Formats];

        public string[] GetFormats(bool autoConvert) => GetFormats();

        public bool GetDataPresent(string format) => transfer.Contains(format, autoConvert: true);

        public bool GetDataPresent(string format, bool autoConvert) => GetDataPresent(format);

        public bool GetDataPresent(Type format) => GetDataPresent(format.OrThrowIfNull().FullName!);

        public object? GetData(string format) => transfer.GetData(format, autoConvert: true) switch
        {
            byte[] image when IsImage(format) => DecodeImage(image),
            byte[] bytes => new MemoryStream(bytes),
            var other => other,
        };

        public object? GetData(string format, bool autoConvert) => GetData(format);

        public object? GetData(Type format) => GetData(format.OrThrowIfNull().FullName!);

        public bool TryGetData<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(
            [NotNullWhen(true), MaybeNullWhen(false)] out T data) => TryGetData(typeof(T).FullName!, out data);

        public bool TryGetData<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(
            string format,
            [NotNullWhen(true), MaybeNullWhen(false)] out T data)
        {
            if (GetData(format) is T typed)
            {
                data = typed;
                return true;
            }

            data = default;
            return false;
        }

        public bool TryGetData<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(
            string format,
            bool autoConvert,
            [NotNullWhen(true), MaybeNullWhen(false)] out T data) => TryGetData(format, out data);

        public bool TryGetData<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(
            string format,
            Func<TypeName, Type?> resolver,
            bool autoConvert,
            [NotNullWhen(true), MaybeNullWhen(false)] out T data)
        {
            ArgumentNullException.ThrowIfNull(resolver);
            return TryGetData(format, out data);
        }

        public void SetData(object? data) => throw IsReadOnly();

        public void SetData(string format, object? data) => throw IsReadOnly();

        public void SetData(Type format, object? data) => throw IsReadOnly();

        public void SetData(string format, bool autoConvert, object? data) => throw IsReadOnly();

        private static InvalidOperationException IsReadOnly()
            => new("What another program copied cannot be changed. Put a new data object on the clipboard.");

        private static bool IsImage(string format)
            => format == DataFormats.Bitmap || format == typeof(Bitmap).FullName;

        private static Bitmap? DecodeImage(byte[] image)
        {
            try
            {
                using MemoryStream stream = new(image);
                using Bitmap decoded = new(stream);
                // A copy of its own: the first one needs the stream for as long as it lives.
                return new Bitmap(decoded);
            }
            catch (Exception exception) when (exception is ArgumentException or ExternalException or IOException)
            {
                return null;
            }
        }
    }
}
#endif
