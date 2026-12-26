using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SLSKDONET.Views.Avalonia;
using Xunit;

namespace SLSKDONET.HeadlessTests;

/// <summary>Home's genre galaxy has the whole width for its planets' orbits, on screen without scrolling.</summary>
[Collection("HeadlessMainWindow")]
public sealed class HomeLayoutHeadlessTests
{
    [Theory]
    [InlineData(1440, true)]
    [InlineData(900, false)]
    public void GenreGalaxy_IsWidescreen_AndOnScreen(double width, bool actionsBeside) => HeadlessUiHost.Run(s =>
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
            var (discover, actions, galaxy) = (In("DiscoverPanel"), In("SuggestedCard"), In("GenreCard"));
            Assert.Equal(In("DiscoverRow").Width, galaxy.Width, 1.0);
            Assert.True(galaxy.Width > galaxy.Height * 2.5, $"{galaxy}");
            Assert.True(galaxy.Y >= discover.Bottom, $"{galaxy} under {discover}");
            Assert.False(discover.Intersects(actions) || galaxy.Intersects(actions), $"{discover} {galaxy} {actions}");
            Assert.Equal(actionsBeside, actions.X >= discover.Right);
            var status = In("StatusCard");
            Assert.True(status.Y >= actions.Bottom && status.X == actions.X, $"{status} under {actions}");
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
