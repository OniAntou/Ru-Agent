using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Draws the agent border into a window with Direct3D 11 and DirectComposition (ADR 0073), after
/// DSH's D3D12 presenter: one premultiplied composition swap chain per strip, so the window's empty
/// middle costs nothing and nothing is read back to the CPU. Used on the border's own thread only.
/// The strip layout and the DirectComposition vtable calls are ported from DSH's BorderLighting.cs (MIT,
/// Copyright (c) 2026 DeepSeek; the licence text is in Border/BorderColor.hlsli).
/// </summary>
internal sealed unsafe class AgentBorderRenderer : IDisposable
{
    // Matches BorderParameters in Border.hlsl: six 16-byte registers.
    [StructLayout(LayoutKind.Sequential)]
    private struct Parameters
    {
        public Vector4 Strip;
        public Vector4 Window;
        public Vector4 Timing;
        public Vector4 Base;
        public Vector4 Mid;
        public Vector4 Accent;
    }

    private sealed class StripChain(IDXGISwapChain1 chain, int width, int height) : IDisposable
    {
        public IDXGISwapChain1 Chain { get; } = chain;
        public int Width { get; set; } = width;
        public int Height { get; set; } = height;
        public ID3D11RenderTargetView? Target { get; set; }

        public void Dispose()
        {
            Target?.Dispose();
            Chain.Dispose();
        }
    }

    private const int MaxStrips = 4;
    private static readonly Lazy<(byte[] Vertex, byte[] Pixel)> Shaders = new(Compile);

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGIFactory2 _factory;
    private readonly ID3D11VertexShader _vertex;
    private readonly ID3D11PixelShader _pixel;
    private readonly ID3D11RasterizerState _rasterizer;
    private readonly ID3D11Buffer _constants;
    private readonly StripChain?[] _chains = new StripChain?[MaxStrips];
    private readonly (nint Container, nint Content)[] _visuals = new (nint, nint)[MaxStrips];
    private nint _composition, _target, _root;

    private AgentBorderRenderer(nint window)
    {
        try
        {
            var shaders = Shaders.Value;
            D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out _device!, out _context!).CheckError();
            using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
            using (var adapter = dxgiDevice.GetAdapter())
                _factory = adapter.GetParent<IDXGIFactory2>();
            _vertex = _device.CreateVertexShader(shaders.Vertex);
            _pixel = _device.CreatePixelShader(shaders.Pixel);
            _rasterizer = _device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
            _constants = _device.CreateBuffer(new BufferDescription((uint)sizeof(Parameters), BindFlags.ConstantBuffer));

            _composition = Composition.CreateDevice();
            _target = Composition.CreateTargetForHwnd(_composition, window);
            _root = Composition.CreateVisual(_composition);
            for (var index = 0; index < MaxStrips; index++)
            {
                var container = Composition.CreateVisual(_composition);
                var content = Composition.CreateVisual(_composition);
                Composition.AddVisual(container, content);
                _visuals[index] = (container, content);
            }

            Composition.SetRoot(_target, _root);
            Composition.Commit(_composition);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>A renderer for <paramref name="window"/>; throws when the GPU or composition refuses.</summary>
    public static AgentBorderRenderer Create(nint window) => new(window);

    /// <summary>
    /// Draws the border of a <paramref name="width"/> by <paramref name="height"/> device-pixel
    /// window at <paramref name="seconds"/> into its entrance, and shows it in one composition commit.
    /// </summary>
    public void Render(int width, int height, double scale, double radius, double seconds, bool background)
    {
        var band = (int)Math.Ceiling(Math.Max(AgentBorder.Band, radius + 32) * scale);
        var strips = AgentBorder.Strips(width, height, band);
        var (low, middle, high) = AgentBorder.Palette(background);
        var parameters = new Parameters
        {
            Window = new Vector4((float)(width / scale), (float)(height / scale), (float)radius, (float)scale),
            Timing = new Vector4((float)Math.Min(seconds, AgentBorder.EntranceSeconds), 0, 0, 0),
            Base = Color(low),
            Mid = Color(middle),
            Accent = Color(high),
        };

        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.RSSetState(_rasterizer);
        _context.VSSetShader(_vertex);
        _context.PSSetShader(_pixel);
        _context.VSSetConstantBuffer(0, _constants);
        _context.PSSetConstantBuffer(0, _constants);
        for (var index = 0; index < strips.Count; index++)
        {
            var strip = strips[index];
            var chain = Chain(index, strip.Width, strip.Height);
            parameters.Strip = new Vector4(strip.X, strip.Y, 0, 0);
            _context.UpdateSubresource(parameters, _constants);
            _context.OMSetRenderTargets(chain.Target!);
            _context.ClearRenderTargetView(chain.Target!, new Color4(0, 0, 0, 0));
            _context.RSSetViewport(new Viewport(strip.Width, strip.Height));
            _context.Draw(3, 0);
            chain.Chain.Present(0, PresentFlags.None).CheckError();
        }

        Composition.RemoveAllVisuals(_root);
        for (var index = 0; index < strips.Count; index++)
        {
            var strip = strips[index];
            var (container, content) = _visuals[index];
            Composition.SetContent(content, _chains[index]!.Chain.NativePointer);
            var clip = new ClipRect(0, 0, strip.Width, strip.Height);
            Composition.SetClip(content, &clip);
            var place = new Placement(1, 0, 0, 1, strip.X, strip.Y);
            Composition.SetTransform(container, &place);
            Composition.AddVisual(_root, container);
        }

        Composition.Commit(_composition);
        // Strips the window no longer needs give their memory back.
        for (var index = strips.Count; index < MaxStrips; index++)
        {
            _chains[index]?.Dispose();
            _chains[index] = null;
        }
    }

    /// <summary>
    /// The swap chain of strip <paramref name="index"/>, at least the strip's size. Sizes round up
    /// so a resize drag rarely reallocates, and shrink only when far too large.
    /// </summary>
    private StripChain Chain(int index, int width, int height)
    {
        var alignedWidth = (Math.Max(1, width) + 63) / 64 * 64;
        var alignedHeight = (Math.Max(1, height) + 31) / 32 * 32;
        if (_chains[index] is not { } chain)
        {
            var created = _factory.CreateSwapChainForComposition(_device, new SwapChainDescription1
            {
                Width = (uint)alignedWidth,
                Height = (uint)alignedHeight,
                Format = Format.B8G8R8A8_UNorm,
                BufferCount = 2,
                BufferUsage = Usage.RenderTargetOutput,
                SampleDescription = new SampleDescription(1, 0),
                SwapEffect = SwapEffect.FlipSequential,
                Scaling = Scaling.Stretch,
                AlphaMode = AlphaMode.Premultiplied,
            });
            chain = _chains[index] = new StripChain(created, alignedWidth, alignedHeight);
        }
        else if (chain.Width < width || chain.Height < height || chain.Width > alignedWidth + 256 || chain.Height > alignedHeight + 128)
        {
            chain.Target?.Dispose();
            chain.Target = null;
            chain.Chain.ResizeBuffers(2, (uint)alignedWidth, (uint)alignedHeight, Format.B8G8R8A8_UNorm, SwapChainFlags.None).CheckError();
            chain.Width = alignedWidth;
            chain.Height = alignedHeight;
        }

        if (chain.Target is null)
        {
            using var buffer = chain.Chain.GetBuffer<ID3D11Texture2D>(0);
            chain.Target = _device.CreateRenderTargetView(buffer);
        }

        return chain;
    }

    private static Vector4 Color(AgentBorder.Rgb color) => new(color.R / 255f, color.G / 255f, color.B / 255f, 1);

    private static (byte[] Vertex, byte[] Pixel) Compile()
    {
        static string Source(string name)
        {
            using var stream = typeof(AgentBorderRenderer).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The border shader resource {name} is missing.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        var source = Source("RuAgent.Broker.Border.Border.hlsl")
            .Replace("#include \"BorderColor.hlsli\"", Source("RuAgent.Broker.Border.BorderColor.hlsli"), StringComparison.Ordinal);
        byte[] Stage(string entry, string profile) =>
            Compiler.Compile(source, entry, "Border.hlsl", profile, ShaderFlags.OptimizationLevel3).ToArray();
        return (Stage("borderVertex", "vs_5_0"), Stage("borderFragment", "ps_5_0"));
    }

    /// <summary>Compiles the shaders now, off the border's first frame; failures surface at first use.</summary>
    public static void Prepare()
    {
        try
        {
            _ = Shaders.Value;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Create reports the same failure when the border is first shown.
        }
    }

    public void Dispose()
    {
        if (_composition != 0 && _target != 0)
        {
            try
            {
                Composition.SetRoot(_target, 0);
                Composition.Commit(_composition);
            }
            catch (Exception error) when (error is COMException or SEHException)
            {
                // A lost device still releases every pointer below.
            }
        }

        for (var index = 0; index < MaxStrips; index++)
        {
            Release(ref _visuals[index].Content);
            Release(ref _visuals[index].Container);
            _chains[index]?.Dispose();
            _chains[index] = null;
        }

        Release(ref _root);
        Release(ref _target);
        Release(ref _composition);
        _constants?.Dispose();
        _rasterizer?.Dispose();
        _pixel?.Dispose();
        _vertex?.Dispose();
        _factory?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
    }

    private static void Release(ref nint pointer)
    {
        if (pointer == 0) return;
        Marshal.Release(pointer);
        pointer = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ClipRect(float left, float top, float right, float bottom)
    {
        public readonly float Left = left, Top = top, Right = right, Bottom = bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Placement(float m11, float m12, float m21, float m22, float dx, float dy)
    {
        public readonly float M11 = m11, M12 = m12, M21 = m21, M22 = m22, DX = dx, DY = dy;
    }

    /// <summary>
    /// The few DirectComposition calls the border needs, through the COM vtables as DSH calls them,
    /// so Ru takes no extra package for them.
    /// </summary>
    private static class Composition
    {
        private static readonly Guid DesktopDevice = new("5F4633FE-1E08-4CB8-8C75-CE24333F5602");

        [DllImport("dcomp.dll", ExactSpelling = true)]
        private static extern int DCompositionCreateDevice2(nint renderingDevice, in Guid iid, out nint device);

        private static nint Method(nint instance, int slot) => (*(nint**)instance)[slot];

        public static nint CreateDevice()
        {
            Marshal.ThrowExceptionForHR(DCompositionCreateDevice2(0, in DesktopDevice, out var device));
            return device;
        }

        // IDCompositionDevice2::Commit
        public static void Commit(nint device) =>
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int>)Method(device, 3))(device));

        // IDCompositionDevice2::CreateVisual
        public static nint CreateVisual(nint device)
        {
            nint visual;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(device, 6))(device, &visual));
            return visual;
        }

        // IDCompositionDesktopDevice::CreateTargetForHwnd, topmost among the window's own content.
        public static nint CreateTargetForHwnd(nint device, nint window)
        {
            nint target;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Method(device, 24))(device, window, 1, &target));
            return target;
        }

        // IDCompositionTarget::SetRoot
        public static void SetRoot(nint target, nint visual) =>
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(target, 3))(target, visual));

        // IDCompositionVisual::SetTransform(const D2D_MATRIX_3X2_F&)
        public static void SetTransform(nint visual, Placement* matrix) =>
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, Placement*, int>)Method(visual, 8))(visual, matrix));

        // IDCompositionVisual::SetClip(const D2D_RECT_F&)
        public static void SetClip(nint visual, ClipRect* rect) =>
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, ClipRect*, int>)Method(visual, 14))(visual, rect));

        // IDCompositionVisual::SetContent
        public static void SetContent(nint visual, nint content) =>
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(visual, 15))(visual, content));

        // IDCompositionVisual::AddVisual, above its siblings.
        public static void AddVisual(nint parent, nint child) =>
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int, nint, int>)Method(parent, 16))(parent, child, 1, 0));

        // IDCompositionVisual::RemoveAllVisuals
        public static void RemoveAllVisuals(nint parent) =>
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int>)Method(parent, 18))(parent));
    }
}
