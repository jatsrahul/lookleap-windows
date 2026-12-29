using System.Runtime.InteropServices;
using LookLeap.App;

namespace LookLeap.WindowsTests;

public sealed class EyeWindowsTests
{
    [Fact]
    public void TheWheelEventHasTheSizeWindowsExpects()
    {
        // 64-bit Windows: 4 bytes of type, 4 of padding, 32 of MOUSEINPUT.
        Assert.Equal(8, IntPtr.Size);
        Assert.Equal(32, Marshal.SizeOf<NativeMethods.MOUSEINPUT>());
        Assert.Equal(40, Marshal.SizeOf<NativeMethods.INPUT>());
        Assert.Equal(8, (int)Marshal.OffsetOf<NativeMethods.INPUT>(nameof(NativeMethods.INPUT.mi)));
    }

    [Fact]
    public void AWheelEventCarriesTheLines()
    {
        var input = ScrollPoster.Event(2);
        Assert.Equal(NativeMethods.INPUT_MOUSE, input.type);
        Assert.Equal(NativeMethods.MOUSEEVENTF_WHEEL, input.mi.dwFlags);
        Assert.Equal(-80, input.mi.mouseData);
        Assert.False(ScrollPoster.Post(0));
    }
}
