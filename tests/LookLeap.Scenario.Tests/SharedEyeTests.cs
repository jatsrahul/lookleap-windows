using LookLeap.App;
using LookLeap.Core;

namespace LookLeap.ScenarioTests;

// The pure parts of the eye features in the app: whole lines from fractions,
// telling the app's own scrolling from the hand, where windows and the pill
// go, and the words that depend on state.

public sealed class SharedEyeTests
{
    [Fact]
    public void FractionsAddUpToWholeLines()
    {
        var lines = new ScrollAccumulator();
        Assert.Equal(0, lines.Add(0.4));
        Assert.Equal(0, lines.Add(0.4));
        Assert.Equal(1, lines.Add(0.4));
        Assert.Equal(0.2, lines.Carried, 9);
        Assert.Equal(-1, lines.Add(-1.5));
        Assert.Equal(ScrollAccumulator.MostLinesAtOnce, lines.Add(50));
        Assert.Equal(0, lines.Add(double.NaN));
        lines.Add(0.9);
        lines.Reset();
        Assert.Equal(0, lines.Carried);
    }

    [Fact]
    public void APageDownIsANegativeWheelMovement()
    {
        Assert.Equal(-40, ScrollWheel.Delta(1));
        Assert.Equal(120, ScrollWheel.Delta(-3));
        Assert.Equal(-400, ScrollWheel.Delta(99));
    }

    [Fact]
    public void TheAppsOwnWheelEventsDoNotCountAsTheHand()
    {
        var own = new OwnInputFilter();
        // A key press at 10 s, read half a second later.
        Assert.Equal(0.5, own.SecondsSinceRealInput(10.5, 0.5), 9);
        // The app scrolls; Windows now reports its event as the last input.
        own.NotePost(12);
        Assert.Equal(2.1, own.SecondsSinceRealInput(12.1, 0.11), 9);
        // Still so long after the app has stopped.
        Assert.Equal(5, own.SecondsSinceRealInput(15, 3.0), 9);
        // Real input well after the app's last event is the user's.
        Assert.Equal(0.1, own.SecondsSinceRealInput(16, 0.1), 9);
        Assert.True(own.PostedWithin(12.5, 1));
        Assert.False(own.PostedWithin(16, 1));
    }

    [Fact]
    public void WithOnlyOwnEventsSeenThereWasNoInput()
    {
        var own = new OwnInputFilter();
        own.NotePost(5);
        Assert.True(double.IsPositiveInfinity(own.SecondsSinceRealInput(5.05, 0.05)));
    }

    [Fact]
    public void WhileScrollingAKeyOrAMovedCursorIsSeen()
    {
        var hands = new HandTracker();
        hands.Sample(1, 10, 10, 100, false);
        var still = hands.Sample(2, 10, 10, 101, false, keyDown: false, ownScrolling: true);
        Assert.True(still.SecondsSinceKey > 50);
        // The system's counter was overwritten by the app's event, but the cursor moved.
        var moved = hands.Sample(3, 40, 10, 102, false, ownScrolling: true);
        Assert.Equal(0, moved.SecondsSinceMouseMove, 9);
        var key = hands.Sample(4, 40, 10, 103, false, keyDown: true, ownScrolling: true);
        Assert.Equal(0, key.SecondsSinceKey, 9);
        // The app's own move is still not the hand.
        hands.NoteOwnMove(500, 500);
        Assert.Equal(2, hands.Sample(5, 500, 500, 104, false, ownScrolling: true).SecondsSinceMouseMove, 9);
    }

    [Fact]
    public void AWindowKeepsItsPlaceAndShrinksOnlyWhenItMust()
    {
        var source = new ScreenRect(0, 0, 1920, 1040);
        var target = new ScreenRect(1920, 0, 1280, 680);
        Assert.Equal(new ScreenRect(1920, 0, 400, 300), WindowPlacement.Frame(new ScreenRect(0, 0, 400, 300), source, target));
        Assert.Equal(
            new ScreenRect(2800, 380, 400, 300),
            WindowPlacement.Frame(new ScreenRect(1520, 740, 400, 300), source, target));
        Assert.Equal(
            new ScreenRect(2360, 190, 400, 300),
            WindowPlacement.Frame(new ScreenRect(760, 370, 400, 300), source, target));
        Assert.Equal(target, WindowPlacement.Frame(new ScreenRect(-8, -8, 1900, 1000), source, target));
        Assert.Null(WindowPlacement.Overlap(source, target));
        Assert.True(WindowPlacement.IsShellClass("Shell_TrayWnd"));
        Assert.False(WindowPlacement.IsShellClass("Notepad"));
    }

    [Fact]
    public void ThePillStaysOnTheDisplay()
    {
        var display = new ScreenRect(0, 0, 1000, 800);
        Assert.Equal(new ScreenPoint(118, 118), PillPlacement.Corner(new ScreenPoint(100, 100), 200, 26, display));
        Assert.Equal(new ScreenPoint(772, 746), PillPlacement.Corner(new ScreenPoint(990, 790), 200, 26, display));
    }

    [Fact]
    public void TheWordsFollowTheState()
    {
        Assert.Equal("Saving in 7…  Press Enter, Space or click to save now.\nR to try again.  Esc to throw it away.",
            PanelText.SaveNotice(7));
        Assert.StartsWith("Press Enter, Space or click to save it anyway.", PanelText.SaveNotice(null));
        Assert.Contains("Ctrl+Alt+Shift+F11", PanelText.ScrollCaption(taken: false));
        Assert.EndsWith("is in use by another app.", PanelText.ScrollCaption(taken: true));
        Assert.Equal("Press Ctrl+Alt+Shift+F10.", PanelText.SendWindowCaption(taken: false));
        Assert.Equal("Where I look", PanelText.TitleOf(JumpTarget.Gaze));
        Assert.Equal("Looking at: 62% across, 40% down (steady)", PanelText.PreviewGaze(0.62, 0.4, true));
        Assert.Equal("Eyes: open 0.28", PanelText.PreviewEyes(0.281));
    }

    /// <summary>
    /// The way every camera frame goes, down to what the app receives: a shut
    /// eye must still read as shut at the end of it. (It once did not, and no
    /// blink could start scrolling.)
    /// </summary>
    [Fact]
    public void HowOpenTheEyesAreReachesTheApp()
    {
        var blink = BlinkFootage.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "blink"))!;
        var clock = 0.0;
        using var pipeline = new FramePipeline(() => clock);
        double Openness(int number)
        {
            clock += 1;
            var picture = Picture.Read(blink.FramePath("plain", number));
            Assert.Equal(FrameOutcome.Handled, pipeline.Process(
                picture.Bgra, picture.Width, picture.Height, picture.Stride, out var sample, out _));
            Assert.NotNull(sample?.EyeOpenness);
            return sample!.EyeOpenness!.Value;
        }
        var open = Openness(100);
        Assert.True(Openness(112) < 0.55 * open);
        // A frame in which nothing moved answers with the reading before it.
        pipeline.SetStillFrameReuse(true);
        Openness(100);
        Openness(100);
    }
}
