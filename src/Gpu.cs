using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3D9;
using Vortice.DXGI;
using Vortice.Mathematics;
using D3D9Format = Vortice.Direct3D9.Format;
using D3D11Usage = Vortice.Direct3D11.ResourceUsage;

namespace ControlCentre
{
    // One glass shape, in screen pixels.
    internal record struct GlassShape(float X, float Y, float Width, float Height, float Radius, float Bevel);

    // The live background, drawn entirely on the graphics card: desktop duplication supplies the screen
    // as a texture, shaders blur it and draw the glass, and WPF shows the result through a D3DImage.
    // The overlay window must already be excluded from capture, or it would photograph itself.
    internal sealed class GpuBackdrop : IDisposable
    {
        private const string Shaders = @"
Texture2D image : register(t0);
Texture2D original : register(t1);
SamplerState smooth : register(s0);
cbuffer Data : register(b0)
{
    float4 rect;     // glass: x, y, width, height
    float4 shape;    // glass: radius, bevel, pixel density. blur: step x, step y, sigma
    float4 screen;   // width, height, mip level to read when blurring, how far open (0 to 1)
};

float4 Full(uint id : SV_VertexID) : SV_Position
{
    return float4((id << 1 & 2) * 2.0 - 1, 1 - (id & 2) * 2.0, 0, 1);
}

float3 Grade(float3 c, float saturation, float gain, float lift)
{
    float grey = dot(c, float3(0.299, 0.587, 0.114));
    return saturate((grey + (c - grey) * saturation) * gain + lift / 255);
}

// One direction of a Gaussian blur; also used to shrink, so it samples by position.
float4 Blur(float4 position : SV_Position) : SV_Target
{
    float2 uv = position.xy / screen.xy;
    int reach = (int)ceil(shape.z * 2.5);
    float4 sum = 0;
    float total = 0;
    for (int i = -reach; i <= reach; i++)
    {
        float weight = exp(-0.5 * i * i / (shape.z * shape.z));
        sum += image.SampleLevel(smooth, uv + shape.xy * i, screen.z) * weight;
        total += weight;
    }
    return sum / total;
}

float4 Background(float4 position : SV_Position) : SV_Target
{
    float3 c = image.SampleLevel(smooth, position.xy / screen.xy, 0).rgb;
    float3 before = original.Load(int3(position.xy, 0)).rgb;
    return float4(lerp(before, Grade(c, 1.25, 0.76, 6), screen.w), 1);
}

// A rounded slab of glass: the background bends and splits colour near the rim,
// and the rim catches light from the top left.
float4 Glass(float4 position : SV_Position) : SV_Target
{
    float2 size = rect.zw;
    float2 local = position.xy - rect.xy - size / 2;
    float radius = min(shape.x, min(size.x, size.y) / 2);
    float bevel = max(1, min(shape.y, min(size.x, size.y) / 2));
    float density = shape.z;

    float2 q = abs(local) - (size / 2 - radius);
    float d;
    float2 n;
    if (q.x > 0 && q.y > 0) { float len = length(q); d = len - radius; n = q / len; }
    else if (q.x > q.y) { d = q.x - radius; n = float2(1, 0); }
    else { d = q.y - radius; n = float2(0, 1); }
    n *= sign(local);

    float alpha = saturate(0.5 - d) * screen.w;
    float depth = max(0, -d);
    float edge = max(0, 1 - depth / bevel);
    float bend = edge * edge * edge * bevel * 1.5;
    float facing = abs(dot(n, float2(-0.6, -0.8)));
    float rim = exp(-depth / (1.1 * density)) * (0.12 + 0.62 * facing * facing * facing);
    float light = min(1, rim + edge * edge * (0.03 + 0.11 * facing));

    float3 c;
    c.r = Grade(image.SampleLevel(smooth, (position.xy + n * bend * 1.12) / screen.xy, 0).rgb, 1.6, 0.74, 30).r;
    c.g = Grade(image.SampleLevel(smooth, (position.xy + n * bend) / screen.xy, 0).rgb, 1.6, 0.74, 30).g;
    c.b = Grade(image.SampleLevel(smooth, (position.xy + n * bend * 0.88) / screen.xy, 0).rgb, 1.6, 0.74, 30).b;
    c += (1 - c) * light;
    return float4(c * alpha, alpha);
}";

        [StructLayout(LayoutKind.Sequential)]
        private struct Data
        {
            public float X, Y, Width, Height;
            public float A, B, C, D;
            public float ScreenWidth, ScreenHeight, Mip, Amount;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();

        private readonly ID3D11Device device;
        private readonly ID3D11DeviceContext context;
        private readonly IDXGIOutput1 output;
        private readonly ID3D11VertexShader vertex;
        private readonly ID3D11PixelShader blur, background, glass;
        private readonly ID3D11Buffer constants;
        private readonly ID3D11SamplerState sampler;
        private readonly ID3D11BlendState blend;
        private readonly ID3D11Texture2D screen, target;
        private readonly ID3D11ShaderResourceView screenView;
        private readonly ID3D11Texture2D[] small = new ID3D11Texture2D[3];
        private readonly ID3D11ShaderResourceView[] smallView = new ID3D11ShaderResourceView[3];
        private readonly ID3D11RenderTargetView[] smallTarget = new ID3D11RenderTargetView[3];
        private readonly ID3D11RenderTargetView targetView;
        private readonly IDirect3D9Ex d3d9;
        private readonly IDirect3DDevice9Ex device9;
        private readonly IDirect3DTexture9 shared;
        private readonly IDirect3DSurface9 surface;
        private IDXGIOutputDuplication duplication;
        private readonly ID3D11Query finished;
        private readonly int smallWidth, smallHeight;
        private bool captured;
        private bool unproven;   // nothing but blank pictures since capture last started
        private long retryAt;

        public IntPtr Monitor { get; }
        public int Width { get; }
        public int Height { get; }
        public D3DImage Image { get; } = new D3DImage();

        public GpuBackdrop(IntPtr monitor, double blurStrength)
        {
            Monitor = monitor;
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            IDXGIAdapter1 adapter = null;
            // The device has to live on the adapter that drives this monitor.
            for (uint a = 0; output == null && factory.EnumAdapters1(a, out var candidate).Success; a++)
            {
                for (uint o = 0; candidate.EnumOutputs(o, out var found).Success; o++)
                {
                    var description = found.Description;
                    if (description.Monitor == monitor && description.Rotation is ModeRotation.Identity or ModeRotation.Unspecified)
                    {
                        output = found.QueryInterface<IDXGIOutput1>();
                        adapter = candidate;
                        Width = description.DesktopCoordinates.Right - description.DesktopCoordinates.Left;
                        Height = description.DesktopCoordinates.Bottom - description.DesktopCoordinates.Top;
                    }
                    found.Dispose();
                    if (output != null) break;
                }
                if (output == null) candidate.Dispose();
            }
            if (output == null) throw new NotSupportedException("No unrotated graphics output for this monitor.");

            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 }, out device, out context).CheckError();
            var luid = adapter.Description1.Luid;
            adapter.Dispose();

            vertex = device.CreateVertexShader(Compile("Full", "vs_4_0").Span);
            blur = device.CreatePixelShader(Compile("Blur", "ps_4_0").Span);
            background = device.CreatePixelShader(Compile("Background", "ps_4_0").Span);
            glass = device.CreatePixelShader(Compile("Glass", "ps_4_0").Span);
            constants = device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<Data>(), BindFlags.ConstantBuffer));
            sampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp));
            blend = device.CreateBlendState(new BlendDescription(Vortice.Direct3D11.Blend.One, Vortice.Direct3D11.Blend.InverseSourceAlpha));

            // The captured screen, with mip levels so shrinking it averages properly.
            screen = Texture(Width, Height, 3, BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceOptionFlags.GenerateMips);
            screenView = device.CreateShaderResourceView(screen);
            smallWidth = Math.Max(1, Width / 4);
            smallHeight = Math.Max(1, Height / 4);
            for (int i = 0; i < small.Length; i++)
            {
                small[i] = Texture(smallWidth, smallHeight, 1, BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceOptionFlags.None);
                smallView[i] = device.CreateShaderResourceView(small[i]);
                smallTarget[i] = device.CreateRenderTargetView(small[i]);
            }
            target = Texture(Width, Height, 1, BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceOptionFlags.Shared);
            targetView = device.CreateRenderTargetView(target);
            finished = device.CreateQuery(new QueryDescription(Vortice.Direct3D11.QueryType.Event));
            SharpSigma = (float)(1.75 * blurStrength);
            SoftSigma = (float)(3.0 * blurStrength);

            // WPF only takes Direct3D 9 surfaces, so open the finished texture from a D3D9 device.
            d3d9 = D3D9.Direct3DCreate9Ex();
            uint index = 0;
            for (uint i = 0; i < d3d9.AdapterCount; i++)
                if (d3d9.GetAdapterLuid(i).Equals(luid)) { index = i; break; }
            var present = new Vortice.Direct3D9.PresentParameters
            {
                Windowed = true, SwapEffect = Vortice.Direct3D9.SwapEffect.Discard, DeviceWindowHandle = GetDesktopWindow(),
                BackBufferWidth = 1, BackBufferHeight = 1, BackBufferFormat = D3D9Format.Unknown,
            };
            device9 = d3d9.CreateDeviceEx(index, DeviceType.Hardware, IntPtr.Zero,
                CreateFlags.HardwareVertexProcessing | CreateFlags.Multithreaded | CreateFlags.FpuPreserve, present);
            using var resource = target.QueryInterface<IDXGIResource>();
            var handle = resource.SharedHandle;
            shared = device9.CreateTexture((uint)Width, (uint)Height, 1, Vortice.Direct3D9.Usage.RenderTarget, D3D9Format.A8R8G8B8, Pool.Default, ref handle);
            surface = shared.GetSurfaceLevel(0);
            Image.IsFrontBufferAvailableChanged += (_, _) => { if (Image.IsFrontBufferAvailable) Attach(); };
            Attach();
        }

        private float SharpSigma { get; }
        private float SoftSigma { get; }

        private static ReadOnlyMemory<byte> Compile(string entry, string profile) => Compiler.Compile(Shaders, entry, "glass.hlsl", profile);

        private ID3D11Texture2D Texture(int width, int height, int mips, BindFlags bind, ResourceOptionFlags options) =>
            device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)width, Height = (uint)height, MipLevels = (uint)mips, ArraySize = 1,
                Format = Vortice.DXGI.Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
                Usage = D3D11Usage.Default, BindFlags = bind, MiscFlags = options,
            });

        private void Attach()
        {
            Image.Lock();
            Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surface.NativePointer);
            Image.Unlock();
        }

        public void Start()
        {
            Stop();
            duplication = output.DuplicateOutput(device);
            unproven = true;
        }

        public void Stop()
        {
            duplication?.Dispose();
            duplication = null;
        }

        // Takes the newest screen image if there is one. Never waits.
        public bool Capture()
        {
            if (duplication == null && !Reconnect()) return false;
            var result = duplication.AcquireNextFrame(0, out var info, out var resource);
            if (result == Vortice.DXGI.ResultCode.WaitTimeout) return false;
            if (result == Vortice.DXGI.ResultCode.AccessLost) { Stop(); return false; }   // mode change, lock screen, UAC
            result.CheckError();
            try
            {
                if (info.LastPresentTime == 0 && captured) return false;   // only the mouse moved
                using var texture = resource.QueryInterface<ID3D11Texture2D>();
                // Windows can hand over black pictures at first, on some PCs for as long as capture runs.
                // Whatever is showing already is better, so wait for a real one.
                if (unproven && Blank(texture)) return false;
                unproven = false;
                context.CopySubresourceRegion(screen, 0, 0, 0, 0, texture, 0);
                context.GenerateMips(screenView);
                Soften();
                captured = true;
                return true;
            }
            finally
            {
                resource.Dispose();
                duplication.ReleaseFrame();
            }
        }

        private bool Blank(ID3D11Texture2D picture)
        {
            var description = picture.Description;
            description.BindFlags = BindFlags.None;
            description.MiscFlags = ResourceOptionFlags.None;
            description.Usage = D3D11Usage.Staging;
            description.CPUAccessFlags = CpuAccessFlags.Read;
            using var staging = device.CreateTexture2D(description);
            context.CopyResource(staging, picture);
            var map = context.Map(staging, 0, MapMode.Read);
            try
            {
                for (int y = 0; y < Height; y += 8)
                    for (int x = 0; x < Width; x += 8)
                        if ((Marshal.ReadInt32(map.DataPointer, y * (int)map.RowPitch + x * 4) & 0xFFFFFF) != 0) return false;
                return true;
            }
            finally { context.Unmap(staging, 0); }
        }

        // Windows refuses capture while the lock screen or a UAC prompt is up, so keep trying.
        // The last picture stays on screen in the meantime.
        private bool Reconnect()
        {
            if (Environment.TickCount64 < retryAt) return false;
            retryAt = Environment.TickCount64 + 500;
            try { duplication = output.DuplicateOutput(device); unproven = true; }
            catch (SharpGen.Runtime.SharpGenException e) when (e.ResultCode.Code == unchecked((int)0x80070005)   // access denied
                || e.ResultCode == Vortice.DXGI.ResultCode.AccessLost) { return false; }
            return true;
        }

        // Quarter size, then two Gaussian blurs: a light one for the glass and a heavier one behind it.
        private void Soften()
        {
            Prepare(blur, smallWidth, smallHeight);
            // Mip level 2 is the screen already averaged down to quarter size.
            Pass(screenView, smallTarget[2], new Data { A = 1f / smallWidth, C = SharpSigma, Mip = 2 });
            Pass(smallView[2], smallTarget[0], new Data { B = 1f / smallHeight, C = SharpSigma });   // [0] sharp
            Pass(smallView[0], smallTarget[2], new Data { A = 1f / smallWidth, C = SoftSigma });
            Pass(smallView[2], smallTarget[1], new Data { B = 1f / smallHeight, C = SoftSigma });    // [1] soft
        }

        private void Prepare(ID3D11PixelShader shader, int width, int height)
        {
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.VSSetShader(vertex);
            context.PSSetShader(shader);
            context.PSSetSampler(0, sampler);
            context.PSSetConstantBuffer(0, constants);
            context.OMSetBlendState(null);
            context.RSSetViewport(new Vortice.Mathematics.Viewport(0, 0, width, height));
            passWidth = width;
            passHeight = height;
        }

        private int passWidth, passHeight;

        private void Pass(ID3D11ShaderResourceView from, ID3D11RenderTargetView to, Data data)
        {
            data.ScreenWidth = passWidth;
            data.ScreenHeight = passHeight;
            context.UpdateSubresource(in data, constants);
            context.PSSetShaderResource(0, null);   // a texture can't be read and written at once
            context.OMSetRenderTargets(to);
            context.PSSetShaderResource(0, from);
            context.Draw(3, 0);
        }

        // False when WPF can't show the picture at the moment, such as over Remote Desktop.
        // At an amount of 0 it is the screen exactly as it is, at 1 fully blurred with the glass on top.
        public bool Draw(ReadOnlySpan<GlassShape> shapes, float density, float amount)
        {
            if (!captured || !Image.IsFrontBufferAvailable) return false;
            Image.Lock();
            try
            {
                Compose(shapes, density, amount);
                Image.AddDirtyRect(new Int32Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
            }
            finally { Image.Unlock(); }
            return true;
        }

        private void Compose(ReadOnlySpan<GlassShape> shapes, float density, float amount)
        {
            Prepare(background, Width, Height);
            context.PSSetShaderResource(1, screenView);
            Pass(smallView[1], targetView, new Data { Amount = amount });
            context.PSSetShaderResource(1, null);

            context.PSSetShader(glass);
            context.OMSetBlendState(blend);
            foreach (var s in shapes)
            {
                context.RSSetViewport(new Vortice.Mathematics.Viewport(s.X - 1, s.Y - 1, s.Width + 2, s.Height + 2));
                Pass(smallView[0], targetView, new Data { X = s.X, Y = s.Y, Width = s.Width, Height = s.Height, A = s.Radius, B = s.Bevel, C = density, Amount = amount });
            }
            context.PSSetShaderResource(0, null);
            context.OMSetRenderTargets((ID3D11RenderTargetView)null);
            context.End(finished);
            var spin = new System.Threading.SpinWait();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // GetData also flushes. Give up after 100 ms so a lost device can't hang the window.
            while (context.GetData(finished, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code != 0 && clock.ElapsedMilliseconds < 100) spin.SpinOnce(-1);
        }

        // Uses this picture until capture brings a newer one.
        public void Show(System.Drawing.Bitmap picture)
        {
            var area = new System.Drawing.Rectangle(0, 0, Width, Height);
            var data = picture.LockBits(area, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            context.UpdateSubresource(screen, 0, null, data.Scan0, (uint)data.Stride, 0);
            picture.UnlockBits(data);
            context.GenerateMips(screenView);
            Soften();
            captured = true;
        }

        public System.Drawing.Bitmap Preview(System.Drawing.Bitmap wallpaper, ReadOnlySpan<GlassShape> shapes, float density)
        {
            Show(wallpaper);
            Compose(shapes, density, 1);

            var description = target.Description;
            description.BindFlags = BindFlags.None;
            description.MiscFlags = ResourceOptionFlags.None;
            description.Usage = D3D11Usage.Staging;
            description.CPUAccessFlags = CpuAccessFlags.Read;
            using var staging = device.CreateTexture2D(description);
            context.CopyResource(staging, target);
            var map = context.Map(staging, 0, MapMode.Read);
            using var view = new System.Drawing.Bitmap(Width, Height, (int)map.RowPitch, System.Drawing.Imaging.PixelFormat.Format32bppRgb, map.DataPointer);
            var copy = new System.Drawing.Bitmap(view);
            context.Unmap(staging, 0);
            return copy;
        }

        // Average brightness of what was captured, for checking that the overlay is left out.
        public double CapturedBrightness()
        {
            var description = screen.Description;
            description.MipLevels = 1;
            description.BindFlags = BindFlags.None;
            description.MiscFlags = ResourceOptionFlags.None;
            description.Usage = D3D11Usage.Staging;
            description.CPUAccessFlags = CpuAccessFlags.Read;
            using var staging = device.CreateTexture2D(description);
            context.CopySubresourceRegion(staging, 0, 0, 0, 0, screen, 0);
            var map = context.Map(staging, 0, MapMode.Read);
            double sum = 0;
            int n = 0;
            for (int y = 0; y < Height; y += 16)
                for (int x = 0; x < Width; x += 16, n++)
                {
                    int pixel = Marshal.ReadInt32(map.DataPointer, y * (int)map.RowPitch + x * 4);
                    sum += System.Drawing.Color.FromArgb(pixel).GetBrightness();
                }
            context.Unmap(staging, 0);
            return sum / n;
        }

        public void Dispose()
        {
            Stop();
            Image.Lock();
            Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, IntPtr.Zero);
            Image.Unlock();
            surface.Dispose(); shared.Dispose(); device9.Dispose(); d3d9.Dispose();
            finished.Dispose(); targetView.Dispose(); target.Dispose();
            for (int i = 0; i < small.Length; i++) { smallTarget[i].Dispose(); smallView[i].Dispose(); small[i].Dispose(); }
            screenView.Dispose(); screen.Dispose();
            blend.Dispose(); sampler.Dispose(); constants.Dispose();
            glass.Dispose(); background.Dispose(); blur.Dispose(); vertex.Dispose();
            context.Dispose(); device.Dispose(); output.Dispose();
        }
    }
}
