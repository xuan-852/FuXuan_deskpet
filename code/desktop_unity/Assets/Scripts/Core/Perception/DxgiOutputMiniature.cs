using System;
using System.Runtime.InteropServices;

namespace FuXuanPet.Core.Perception
{
    internal sealed partial class DesktopDuplicationCapture
    {
        private sealed class OutputMiniature : IDisposable
        {
            private static readonly Guid TextureId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            private readonly IntPtr _device, _context;
            private readonly DesktopRect _bounds;
            private readonly CreateTexture _create;
            private readonly CreateView _makeView;
            private readonly CopyRegion _copy;
            private readonly GenerateMipChain _generate;
            private readonly MapTexture _map;
            private readonly UnmapTexture _unmap;
            private IntPtr _mips, _view, _staging;
            private int _width, _height, _mip;
            private int[] _scanline;
            private byte[] _luma;

            public OutputMiniature(IntPtr device, IntPtr context, DesktopRect bounds)
            {
                _device = device; _context = context; _bounds = bounds;
                _create = Method<CreateTexture>(device, 5); // ID3D11Device::CreateTexture2D
                _makeView = Method<CreateView>(device, 7);
                _map = Method<MapTexture>(context, 14); // ID3D11DeviceContext::Map
                _unmap = Method<UnmapTexture>(context, 15);
                _copy = Method<CopyRegion>(context, 46);
                _generate = Method<GenerateMipChain>(context, 54);
                Marshal.AddRef(device);
                Marshal.AddRef(context);
            }

            public bool Sample(IntPtr resource)
            {
                Guid textureId = TextureId;
                if (Marshal.QueryInterface(resource, ref textureId, out IntPtr texture) < 0) return false;
                try
                {
                    if (_staging == IntPtr.Zero && !Create(texture)) return false;
                    _copy(_context, _mips, 0, 0, 0, 0, texture, 0, IntPtr.Zero);
                    if (_mip != 0) _generate(_context, _view);
                    _copy(_context, _staging, 0, 0, 0, 0, _mips, (uint)_mip, IntPtr.Zero);
                    if (_map(_context, _staging, 0, 1, 0, out MappedTexture readback) < 0) return false;
                    try
                    {
                        for (int y = 0; y < _height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(readback.Data, (int)readback.RowPitch * y), _scanline, 0, _width);
                            for (int x = 0; x < _width; x++) _luma[y * _width + x] = PixelLuma(_scanline[x]);
                        }
                        return true;
                    }
                    finally
                    {
                        Array.Clear(_scanline, 0, _scanline.Length);
                        _unmap(_context, _staging, 0);
                    }
                }
                finally { Release(texture); }
            }

            private bool Create(IntPtr texture)
            {
                Method<GetTextureDescription>(texture, 10)(texture, out TextureDescription desc); // ID3D11Texture2D::GetDesc
                if (desc.Format != 87 || desc.Width == 0 || desc.Height == 0 || desc.Samples != 1) return false;
                _width = (int)desc.Width;
                _height = (int)desc.Height;
                while (_width / 2 >= ChangeRadar.Width && _height / 2 >= ChangeRadar.Height)
                {
                    _width /= 2; _height /= 2; _mip++;
                }
                desc.Mips = (uint)_mip + 1;
                desc.ArraySize = 1;
                desc.Usage = 0;
                desc.BindFlags = _mip == 0 ? 0u : 0x28u; // shader resource and render target
                desc.CpuAccess = 0;
                desc.MiscFlags = _mip == 0 ? 0u : 1u;  // generate mip chain
                if (_create(_device, ref desc, IntPtr.Zero, out _mips) < 0) return false;
                if (_mip != 0 && _makeView(_device, _mips, IntPtr.Zero, out _view) < 0) return false;
                desc.Width = (uint)_width;
                desc.Height = (uint)_height;
                desc.Mips = 1;
                desc.Usage = 3; // staging readback (only the small mip)
                desc.BindFlags = desc.MiscFlags = 0;
                desc.CpuAccess = 0x20000;
                if (_create(_device, ref desc, IntPtr.Zero, out _staging) < 0) return false;
                _scanline = new int[_width];
                _luma = new byte[_width * _height];
                return true;
            }

            public void Composite(DesktopRect desktop, byte[] gray)
            {
                // Each atlas cell is sampled at its center in physical virtual-desktop pixels.
                for (int y = 0; y < ChangeRadar.Height; y++)
                {
                    double py = desktop.Top + (y + .5) * desktop.Height / ChangeRadar.Height;
                    if (py < _bounds.Top || py >= _bounds.Bottom) continue;
                    int row = (int)((py - _bounds.Top) * _height / _bounds.Height) * _width;
                    for (int x = 0; x < ChangeRadar.Width; x++)
                    {
                        double px = desktop.Left + (x + .5) * desktop.Width / ChangeRadar.Width;
                        if (px < _bounds.Left || px >= _bounds.Right) continue;
                        gray[y * ChangeRadar.Width + x] = _luma[row + (int)((px - _bounds.Left) * _width / _bounds.Width)];
                    }
                }
            }

            public void Dispose()
            {
                if (_luma != null) Array.Clear(_luma, 0, _luma.Length);
                Release(_staging); Release(_view); Release(_mips); Release(_context); Release(_device);
            }

            [StructLayout(LayoutKind.Sequential)] private struct TextureDescription
            {
                public uint Width, Height, Mips, ArraySize, Format, Samples, Quality, Usage, BindFlags, CpuAccess, MiscFlags;
            }

            [StructLayout(LayoutKind.Sequential)] private struct MappedTexture { public IntPtr Data; public uint RowPitch, DepthPitch; }
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateTexture(IntPtr self, ref TextureDescription desc, IntPtr initialData, out IntPtr texture);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateView(IntPtr self, IntPtr resource, IntPtr desc, out IntPtr view);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void CopyRegion(IntPtr self, IntPtr dest, uint destSubresource, uint x, uint y, uint z, IntPtr source, uint sourceSubresource, IntPtr box);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GenerateMipChain(IntPtr self, IntPtr view);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int MapTexture(IntPtr self, IntPtr resource, uint subresource, uint mapType, uint flags, out MappedTexture mapping);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void UnmapTexture(IntPtr self, IntPtr resource, uint subresource);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GetTextureDescription(IntPtr self, out TextureDescription desc);
        }

        internal static byte PixelLuma(int bgra) =>
            (byte)((29 * (bgra & 255) + 150 * ((bgra >> 8) & 255) + 77 * ((bgra >> 16) & 255)) >> 8);
    }
}
