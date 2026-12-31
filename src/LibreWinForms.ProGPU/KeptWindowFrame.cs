// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using ProGPU.Backend;
using ProGPU.Scene;
using Silk.NET.WebGPU;

namespace LibreWinForms.ProGPU;

/// <summary>
/// The last frame of a window. A new one is drawn over it, only where it differs, and copied to the window: a blinking
/// caret then costs a few pixels instead of the whole form. The WPF windows do the same (ProGpuWpfPartialRedraw), and the
/// same switch turns it off.
/// </summary>
internal sealed unsafe class KeptWindowFrame : IDisposable
{
    private static readonly Lazy<bool> s_isEnabled = new(() => Environment.GetEnvironmentVariable("PROGPU_WPF_PARTIAL_REDRAW") switch
    {
        "0" or "false" => false,
        "1" or "true" => true,
        _ => !AppContext.TryGetSwitch("ProGPU.Wpf.UsePartialRedraw", out bool enabled) || enabled,
    });

    private GpuTexture? _texture;

    /// <summary>Asks for a surface that takes copies, before it is configured.</summary>
    internal static void Prepare(WgpuContext context)
    {
        if (s_isEnabled.Value)
        {
            context.RequestSurfaceCopies();
        }
    }

    /// <summary>Draws with <paramref name="render"/> into the view it is given and brings the picture to the surface.</summary>
    internal void Render(WgpuContext context, Compositor compositor, uint width, uint height,
        Texture* surface, TextureView* surfaceView, Action<nint> render)
    {
        if (!s_isEnabled.Value || !context.SurfaceAcceptsCopies || compositor.Options.PrimarySampleCount != 1)
        {
            render((nint)surfaceView);
            return;
        }

        if (_texture is null || _texture.Width != width || _texture.Height != height || _texture.Format != compositor.RenderFormat)
        {
            Dispose();
            _texture = new GpuTexture(context, width, height, compositor.RenderFormat,
                TextureUsage.RenderAttachment | TextureUsage.CopySrc, "Last window frame", alphaMode: GpuTextureAlphaMode.Premultiplied);
            compositor.ForgetChangedArea();
        }

        // While everything changes, frame after frame, nothing is compared and the copy would be for nothing.
        bool direct = compositor.IsRestingFromChangedArea;
        compositor.DrawChangedAreaOnly = true;
        try
        {
            render(direct ? (nint)surfaceView : (nint)_texture.ViewPtr);
        }
        finally
        {
            compositor.DrawChangedAreaOnly = false;
        }

        if (!direct)
        {
            Copy(context, _texture, surface);
        }
    }

    public void Dispose()
    {
        _texture?.Dispose();
        _texture = null;
    }

    private static void Copy(WgpuContext context, GpuTexture frame, Texture* surface)
    {
        var encoderDescriptor = new CommandEncoderDescriptor();
        CommandEncoder* encoder = context.Api.DeviceCreateCommandEncoder(context.Device, &encoderDescriptor);
        var source = new ImageCopyTexture { Texture = frame.TexturePtr, Aspect = TextureAspect.All };
        var destination = new ImageCopyTexture { Texture = surface, Aspect = TextureAspect.All };
        var size = new Extent3D { Width = frame.Width, Height = frame.Height, DepthOrArrayLayers = 1 };
        context.Api.CommandEncoderCopyTextureToTexture(encoder, &source, &destination, &size);
        var commandsDescriptor = new CommandBufferDescriptor();
        CommandBuffer* commands = context.Api.CommandEncoderFinish(encoder, &commandsDescriptor);
        context.Submit(1, &commands);
        context.Api.CommandBufferRelease(commands);
        context.Api.CommandEncoderRelease(encoder);
    }
}
