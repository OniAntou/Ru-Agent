using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace RuApp.Controls;

/// <summary>Where the sky sits in the window, all in DIPs; the calm zone is relative to the chat area.</summary>
internal readonly record struct NebulaLayout(Vector2 Origin, Vector2 Area, Vector2 Calm, Vector2 CalmHalf);

/// <summary>
/// Draws <see cref="NebulaShader"/> into a <see cref="SwapChainPanel"/> with Direct3D 11.
/// The clouds are soft and slow, so they are drawn small and only when asked; the stars are
/// drawn once per size; each frame only joins the two and adds the sprites.
/// </summary>
internal sealed unsafe class NebulaRenderer : IDisposable
{
    private const int MaxCloudWidth = 1280;

    [StructLayout(LayoutKind.Sequential)]
    private struct Frame
    {
        public Vector2 Origin;
        public float DipsPerPixel;
        public float AreaHeight;
        public Vector4 Calm;
        public Vector4 Canvas;
        public Vector2 TargetSize;
        public float Time;
        public uint FirstSprite;
    }

    public sealed record Shaders(byte[] Full, byte[] Clouds, byte[] Stars, byte[] Sky, byte[] SpriteVertex, byte[] SpritePixel);

    private sealed class Target(ID3D11Texture2D texture, ID3D11RenderTargetView view, ID3D11ShaderResourceView input, int width, int height) : IDisposable
    {
        public ID3D11RenderTargetView View { get; } = view;
        public ID3D11ShaderResourceView Input { get; } = input;
        public int Width { get; } = width;
        public int Height { get; } = height;

        public void Dispose()
        {
            Input.Dispose();
            View.Dispose();
            texture.Dispose();
        }
    }

    private static readonly object s_gate = new();
    private static Task<Shaders>? s_shaders;

    private readonly SwapChainPanel _panel;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGISwapChain1 _swapChain;
    private readonly ID3D11VertexShader _full;
    private readonly ID3D11PixelShader _cloudShader;
    private readonly ID3D11PixelShader _starShader;
    private readonly ID3D11PixelShader _skyShader;
    private readonly ID3D11VertexShader _spriteVertex;
    private readonly ID3D11PixelShader _spritePixel;
    private readonly ID3D11Buffer _constants;
    private readonly ID3D11Buffer _sprites;
    private readonly ID3D11ShaderResourceView _spriteView;
    private readonly ID3D11SamplerState _sampler;
    private readonly ID3D11BlendState _additive;
    private readonly ID3D11RasterizerState _bothSides;
    private readonly NebulaSprite[] _spriteData = new NebulaSprite[NebulaMeteors.Capacity];
    private ID3D11RenderTargetView? _output;
    private Target? _clouds;
    private Target? _stars;
    private int _width, _height;
    private float _scale = 1;
    private Frame _frame;
    private bool _starsStale = true;

    public static Task<Shaders> CompileAsync()
    {
        lock (s_gate)
        {
            if (s_shaders is { IsFaulted: true }) s_shaders = null;
            return s_shaders ??= Task.Run(() =>
            {
                byte[] Compile(string entry, string profile) =>
                    Compiler.Compile(NebulaShader.Source, entry, "nebula.hlsl", profile, ShaderFlags.OptimizationLevel3).ToArray();
                return new Shaders(Compile("VSFull", "vs_5_0"), Compile("PSClouds", "ps_5_0"), Compile("PSStars", "ps_5_0"),
                    Compile("PSSky", "ps_5_0"), Compile("VSSprite", "vs_5_0"), Compile("PSSprite", "ps_5_0"));
            });
        }
    }

    public NebulaRenderer(SwapChainPanel panel, Shaders shaders, int width, int height)
    {
        _panel = panel;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out _device!, out _context!).CheckError();

        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
        using (var adapter = dxgiDevice.GetAdapter())
        using (var factory = adapter.GetParent<IDXGIFactory2>())
        {
            var description = new SwapChainDescription1
            {
                Width = (uint)width,
                Height = (uint)height,
                Format = Format.B8G8R8A8_UNorm,
                BufferCount = 2,
                BufferUsage = Usage.RenderTargetOutput,
                SampleDescription = new SampleDescription(1, 0),
                SwapEffect = SwapEffect.FlipSequential,
                Scaling = Scaling.Stretch,
                AlphaMode = AlphaMode.Ignore,
            };
            _swapChain = factory.CreateSwapChainForComposition(_device, description);
        }

        BlackHoleRenderer.AttachToPanel(panel, _swapChain.NativePointer);

        _full = _device.CreateVertexShader(shaders.Full);
        _cloudShader = _device.CreatePixelShader(shaders.Clouds);
        _starShader = _device.CreatePixelShader(shaders.Stars);
        _skyShader = _device.CreatePixelShader(shaders.Sky);
        _spriteVertex = _device.CreateVertexShader(shaders.SpriteVertex);
        _spritePixel = _device.CreatePixelShader(shaders.SpritePixel);
        _constants = _device.CreateBuffer(new BufferDescription((uint)sizeof(Frame), BindFlags.ConstantBuffer));
        _sprites = _device.CreateBuffer(new BufferDescription((uint)(sizeof(NebulaSprite) * _spriteData.Length),
            BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None,
            ResourceOptionFlags.BufferStructured, (uint)sizeof(NebulaSprite)));
        _spriteView = _device.CreateShaderResourceView(_sprites);
        _sampler = _device.CreateSamplerState(SamplerDescription.LinearClamp);

        var blend = new BlendDescription(Blend.One, Blend.One);
        _additive = _device.CreateBlendState(blend);
        // A streak's winding follows its heading, so neither face may be culled.
        _bothSides = _device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
    }

    /// <summary>
    /// Matches the swap chain to the panel and the sky to the layout. Returns true when
    /// something changed, so the caller knows the clouds must be drawn again.
    /// </summary>
    public bool Resize(int width, int height, float scale, in NebulaLayout layout, Vector4 canvas)
    {
        var sized = width != _width || height != _height || scale != _scale || _output is null;
        var next = _frame;
        next.Origin = layout.Origin;
        next.AreaHeight = layout.Area.Y;
        next.Calm = new Vector4(layout.Calm, layout.CalmHalf.X, layout.CalmHalf.Y);
        next.Canvas = canvas;
        next.TargetSize = new Vector2(width / scale, height / scale);
        var moved = next.Origin != _frame.Origin || next.AreaHeight != _frame.AreaHeight
            || next.Calm != _frame.Calm || next.Canvas != _frame.Canvas;
        _frame = next;

        if (sized)
        {
            _context.ClearState();
            _output?.Dispose();
            _output = null;
            _clouds?.Dispose();
            _stars?.Dispose();
            if (_width != 0) _swapChain.ResizeBuffers(2, (uint)width, (uint)height, Format.B8G8R8A8_UNorm, SwapChainFlags.None).CheckError();
            _width = width;
            _height = height;
            _scale = scale;

            // The swap chain is sized in pixels; the panel in DIPs.
            using (var swapChain2 = _swapChain.QueryInterface<IDXGISwapChain2>())
                swapChain2.MatrixTransform = new Matrix3x2(1 / scale, 0, 0, 1 / scale, 0, 0);
            using (var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0))
                _output = _device.CreateRenderTargetView(backBuffer);

            var shrink = Math.Min(0.5f, MaxCloudWidth / (float)width);
            _clouds = CreateTarget(Math.Max(1, (int)(width * shrink)), Math.Max(1, (int)(height * shrink)), Format.R16G16B16A16_Float);
            _stars = CreateTarget(width, height, Format.R8G8B8A8_UNorm);
        }

        _starsStale |= sized || moved;
        return sized || moved;
    }

    private Target CreateTarget(int width, int height, Format format)
    {
        var texture = _device.CreateTexture2D(new Texture2DDescription(format, (uint)width, (uint)height, 1, 1,
            BindFlags.RenderTarget | BindFlags.ShaderResource));
        return new Target(texture, _device.CreateRenderTargetView(texture), _device.CreateShaderResourceView(texture), width, height);
    }

    public void DrawClouds(float time)
    {
        _frame.Time = time;
        Bind();
        DrawFull(_cloudShader, _clouds!.View, _clouds.Width, _clouds.Height, _frame.TargetSize.X / _clouds.Width);
    }

    /// <summary>Joins clouds and stars, adds the meteors when there are any, and shows the frame.</summary>
    public void Present(NebulaMeteors? meteors, Vector2 calm)
    {
        Bind();
        if (_starsStale)
        {
            DrawFull(_starShader, _stars!.View, _stars.Width, _stars.Height, 1 / _scale);
            _starsStale = false;
        }

        // A texture still bound for writing reads as black, so move the output back first.
        _context.OMSetRenderTargets(_output!);
        _context.PSSetShaderResource(0, _clouds!.Input);
        _context.PSSetShaderResource(1, _stars!.Input);
        DrawFull(_skyShader, _output!, _width, _height, 1 / _scale);
        _context.PSSetShaderResource(0, null!);
        _context.PSSetShaderResource(1, null!);

        if (meteors is not null)
        {
            var (streaks, glows) = meteors.Write(_spriteData, calm);
            _context.UpdateSubresource(_spriteData, _sprites);
            _context.VSSetShader(_spriteVertex);
            _context.VSSetShaderResource(2, _spriteView);
            _context.PSSetShader(_spritePixel);
            _context.OMSetBlendState(_additive);
            Sprites(0, streaks, 32);
            Sprites(streaks, glows, 4);
            _context.OMSetBlendState(null);
        }

        _swapChain.Present(0, PresentFlags.None).CheckError();
    }

    private void Sprites(int first, int count, int vertices)
    {
        if (count == 0) return;
        _frame.FirstSprite = (uint)first;
        _context.UpdateSubresource(_frame, _constants);
        _context.DrawInstanced((uint)vertices, (uint)count, 0, 0);
    }

    private void Bind()
    {
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        _context.RSSetState(_bothSides);
        _context.VSSetConstantBuffer(0, _constants);
        _context.PSSetConstantBuffer(0, _constants);
        _context.PSSetSampler(0, _sampler);
    }

    private void DrawFull(ID3D11PixelShader shader, ID3D11RenderTargetView target, int width, int height, float dipsPerPixel)
    {
        _frame.DipsPerPixel = dipsPerPixel;
        _context.UpdateSubresource(_frame, _constants);
        _context.OMSetRenderTargets(target);
        _context.RSSetViewport(new Viewport(width, height));
        _context.VSSetShader(_full);
        _context.PSSetShader(shader);
        _context.Draw(3, 0);
    }

    public void Dispose()
    {
        try
        {
            BlackHoleRenderer.AttachToPanel(_panel, IntPtr.Zero);
        }
        catch (Exception error) when (error is COMException or InvalidCastException)
        {
            // The panel may already be gone with the window; the swap chain is released below anyway.
        }

        _context.ClearState();
        _clouds?.Dispose();
        _stars?.Dispose();
        _output?.Dispose();
        _additive.Dispose();
        _bothSides.Dispose();
        _sampler.Dispose();
        _spriteView.Dispose();
        _sprites.Dispose();
        _constants.Dispose();
        _spritePixel.Dispose();
        _spriteVertex.Dispose();
        _skyShader.Dispose();
        _starShader.Dispose();
        _cloudShader.Dispose();
        _full.Dispose();
        _swapChain.Dispose();
        _context.Dispose();
        _device.Dispose();
    }
}
