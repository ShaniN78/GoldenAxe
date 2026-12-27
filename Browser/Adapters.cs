using System;
using System.IO;
using System.Reflection;

namespace Avalonia.Input
{
    internal enum Key { None, Left, Right, Up, Down, S, LeftCtrl, RightCtrl, D, Space, LeftShift, RightShift, A, Tab, P, F5, F9, F12, Escape, Pause, Enter, W, F, G, H, I, O, D1, D2, NumPad1, NumPad2, NumPad3 }
}
namespace DTC.Core
{
    public sealed record Rgb(byte R, byte G, byte B)
    {
        public static readonly Rgb Black = new(0, 0, 0), White = new(255, 255, 255);
        public int Bgra => unchecked((int)0xff000000) | R << 16 | G << 8 | B;
        public double Luminosity() => (0.299 * R + 0.587 * G + 0.114 * B) / 255;
    }
}
namespace DTC.Core.Extensions
{
    internal static class Helpers
    {
        public static DirectoryInfo GetAppSettingsPath(this Assembly _) => new("/preferences");
        public static Rgb Lerp(this double t, Rgb a, Rgb b) =>
            new((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }
}
// The build step converts PNGs to a width/height header and straight RGBA bytes.
namespace SkiaSharp
{
    internal readonly record struct SKColor(byte Red, byte Green, byte Blue, byte Alpha)
    {
        public static explicit operator uint(SKColor c) => (uint)(c.Alpha << 24 | c.Red << 16 | c.Green << 8 | c.Blue);
    }
    internal sealed class SKCodec(Stream stream) : IDisposable
    {
        internal Stream Data => stream;
        internal (int Width, int Height) Info { get; } = ReadHeader(stream);
        static (int, int) ReadHeader(Stream s) { using var r = new BinaryReader(s, System.Text.Encoding.UTF8, true); return (r.ReadInt32(), r.ReadInt32()); }
        public static SKCodec Create(Stream s) => new(s);
        public void Dispose() { }
    }
    internal sealed class SKBitmap : IDisposable
    {
        public int Width, Height;
        public SKColor[] Pixels;
        public static SKBitmap Decode(string path)
        {
            using var s = File.OpenRead(path);
            return Decode(SKCodec.Create(s));
        }
        public static SKBitmap Decode(SKCodec c)
        {
            var (w, h) = c.Info;
            var p = new SKColor[w * h];
            c.Data.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(p.AsSpan()));
            return new() { Width = w, Height = h, Pixels = p };
        }
        public void Dispose() { }
    }
}
