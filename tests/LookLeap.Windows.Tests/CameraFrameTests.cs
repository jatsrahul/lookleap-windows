using System.Runtime.InteropServices.WindowsRuntime;
using LookLeap.App;
using Windows.Graphics.Imaging;

namespace LookLeap.WindowsTests;

// A build machine has no camera, so the live camera cannot be tested there.
// These tests run the parts of the camera path that do not need one: getting
// the pixels out of a frame as Windows hands it over, in the two forms
// cameras deliver (BGRA, and the NV12 most webcams use), and what happens
// when the camera asked for is not there.

public sealed class CameraFrameTests
{
    [Fact]
    public void ABgraFrameIsReadPixelForPixel()
    {
        const int width = 64, height = 48;
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = (y * width + x) * 4;
                pixels[at] = (byte)x;
                pixels[at + 1] = (byte)y;
                pixels[at + 2] = (byte)(x + y);
                pixels[at + 3] = 255;
            }
        }
        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
        bitmap.CopyFromBuffer(pixels.AsBuffer());

        int seenWidth = 0, seenHeight = 0, seenStride = 0, wrong = -1;
        bool read = FrameAccess.Read(bitmap, (bgra, w, h, stride) =>
        {
            seenWidth = w;
            seenHeight = h;
            seenStride = stride;
            wrong = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int at = y * stride + x * 4;
                    if (bgra[at] != (byte)x || bgra[at + 1] != (byte)y || bgra[at + 2] != (byte)(x + y)) wrong++;
                }
            }
        });

        Console.WriteLine($"WINDOWS camera frame BGRA {seenWidth}x{seenHeight} stride {seenStride}: wrong pixels={wrong}, copied instead of read in place={FrameAccess.CopiesInstead}");
        Assert.True(read);
        Assert.Equal(width, seenWidth);
        Assert.Equal(height, seenHeight);
        Assert.True(seenStride >= width * 4);
        Assert.Equal(0, wrong);
    }

    [Fact]
    public void AnNv12FrameIsConvertedOnTheWay()
    {
        // Mid grey in NV12: every brightness value 128, both colour values 128.
        const int width = 64, height = 48;
        byte[] grey = new byte[width * height * 3 / 2];
        Array.Fill(grey, (byte)128);
        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Nv12, width, height);
        bitmap.CopyFromBuffer(grey.AsBuffer());

        int seenWidth = 0, seenHeight = 0, lowest = 255, highest = 0;
        bool read = FrameAccess.Read(bitmap, (bgra, w, h, stride) =>
        {
            seenWidth = w;
            seenHeight = h;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int at = y * stride + x * 4;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        lowest = Math.Min(lowest, bgra[at + channel]);
                        highest = Math.Max(highest, bgra[at + channel]);
                    }
                }
            }
        });

        Console.WriteLine($"WINDOWS camera frame NV12 {seenWidth}x{seenHeight}: grey came out between {lowest} and {highest}");
        Assert.True(read);
        Assert.Equal(width, seenWidth);
        Assert.Equal(height, seenHeight);
        // Grey stays grey; the exact number depends on the colour standard Windows assumes.
        Assert.InRange(lowest, 110, 146);
        Assert.InRange(highest, 110, 146);
    }

    [Fact]
    public async Task ACameraThatIsNotThereIsReportedNotCrashedOn()
    {
        using var manager = new CameraManager(new SynchronizationContext());
        CameraFailure? failure = await manager.StartAsync(@"\\?\no-such-camera#lookleap-test");
        Console.WriteLine($"WINDOWS camera that is not there: {failure?.Kind} \"{failure?.Description}\"");
        Assert.NotNull(failure);
        Assert.False(manager.IsRunning);
        Assert.False(string.IsNullOrWhiteSpace(failure.Description));
    }
}
