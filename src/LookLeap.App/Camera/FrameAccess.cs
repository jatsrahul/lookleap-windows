using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using WinRT;

namespace LookLeap.App;

/// <summary>
/// Gets at the pixels of a camera frame without copying them. Windows hands
/// a frame over as a locked block of memory; the way to its address is a
/// small interface (IMemoryBufferByteAccess) that has to be asked for by
/// hand. If that way is closed for some reason, the pixels are copied out
/// instead, which is slower but always works.
/// </summary>
internal static unsafe class FrameAccess
{
    private static readonly Guid ByteAccessId = new("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");
    /// <summary>Set once the direct way has failed; from then on frames are copied.</summary>
    private static volatile bool _copyInstead;

    /// <summary>True once frames are being copied because the direct way failed (for tests and the self-test).</summary>
    internal static bool CopiesInstead => _copyInstead;

    /// <summary>
    /// Hands the pixels of <paramref name="bitmap"/> to <paramref name="use"/>
    /// as BGRA with rows from top to bottom. The memory is only valid during
    /// the call. Returns false when the pixels could not be reached at all.
    /// </summary>
    public static bool Read(SoftwareBitmap bitmap, FrameTap use)
    {
        SoftwareBitmap? converted = null;
        try
        {
            var source = bitmap;
            if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
            {
                // The reader was asked for BGRA; a camera that delivers something else anyway is converted here.
                converted = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                source = converted;
            }
            if (!_copyInstead)
            {
                try
                {
                    if (ReadInPlace(source, use)) return true;
                }
                catch (Exception)
                {
                    // Fall through to copying, now and for every later frame.
                }
                _copyInstead = true;
            }
            return ReadCopy(source, use);
        }
        finally
        {
            converted?.Dispose();
        }
    }

    private static bool ReadInPlace(SoftwareBitmap source, FrameTap use)
    {
        using BitmapBuffer buffer = source.LockBuffer(BitmapBufferAccessMode.Read);
        BitmapPlaneDescription plane = buffer.GetPlaneDescription(0);
        using IMemoryBufferReference reference = buffer.CreateReference();

        var id = ByteAccessId;
        var unknown = ((IWinRTObject)reference).NativeObject.ThisPtr;
        if (Marshal.QueryInterface(unknown, in id, out var access) < 0 || access == IntPtr.Zero) return false;
        try
        {
            byte* data = null;
            uint capacity = 0;
            // The interface has one method of its own, GetBuffer, which comes
            // after the three every COM interface starts with.
            var getBuffer = (delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, int>)(*(void***)access)[3];
            if (getBuffer(access, &data, &capacity) < 0 || data is null) return false;

            long needed = (long)plane.StartIndex + (long)plane.Stride * (plane.Height - 1) + (long)plane.Width * 4;
            if (plane.Width <= 0 || plane.Height <= 0 || plane.Stride < plane.Width * 4 || needed > capacity) return false;
            use(new ReadOnlySpan<byte>(data + plane.StartIndex, (int)(capacity - (uint)plane.StartIndex)),
                plane.Width, plane.Height, plane.Stride);
            return true;
        }
        finally
        {
            Marshal.Release(access);
        }
    }

    private static bool ReadCopy(SoftwareBitmap source, FrameTap use)
    {
        int width = source.PixelWidth;
        int height = source.PixelHeight;
        if (width <= 0 || height <= 0) return false;
        var pixels = new byte[width * height * 4];
        source.CopyToBuffer(pixels.AsBuffer());
        use(pixels, width, height, width * 4);
        return true;
    }
}
