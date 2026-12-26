using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SLSKDONET.Views.Avalonia;
using Xunit;

namespace SLSKDONET.HeadlessTests;

/// <summary>Home's genre galaxy fills the space beside Discover, on screen without scrolling; a narrow window puts it below.</summary>
[Collection("HeadlessMainWindow")]
public sealed class HomeLayoutHeadlessTests
{
    [Theory]
    [InlineData(1440, true)]
    [InlineData(900, false)]
    public void GenreGalaxy_SitsBesideDiscover_OrBelowItWhenNarrow(double width, bool beside) => HeadlessUiHost.Run(s =>
    {
        s.Reset();
        var (w, h) = (s.Window.Width, s.Window.Height);
        (s.Window.Width, s.Window.Height) = (width, 900);
        try
        {
            s.Navigation.NavigateTo("Home");
            for (int i = 0; i < 3; i++) { s.PumpUi(10); s.Window.UpdateLayout(); }
            var page = s.Window.GetVisualDescendants().OfType<HomePage>().Single(p => p.IsEffectivelyVisible);
            Rect In(string name)
            {
                var c = page.FindControl<Control>(name)!;
                return new Rect(c.TranslatePoint(default, page)!.Value, c.Bounds.Size);
            }
            var (discover, galaxy) = (In("DiscoverPanel"), In("GenreCard"));
            Assert.False(discover.Intersects(galaxy), $"{discover} {galaxy}");
            Assert.Equal(beside, galaxy.X >= discover.Right);
            Assert.True(galaxy.Bottom <= page.Bounds.Height && galaxy.Right <= page.Bounds.Width, $"{galaxy} in {page.Bounds.Size}");
        }
        finally
        {
            (s.Window.Width, s.Window.Height) = (w, h);
            s.PumpUi(10);
            s.Reset();
        }
    });
}
