using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SLSKDONET.Data;
using SLSKDONET.Events;
using SLSKDONET.Models;
using SLSKDONET.Services;
using SLSKDONET.ViewModels;
using SLSKDONET.Views.Avalonia;
using SLSKDONET.Views.Avalonia.Controls;
using Xunit;

namespace SLSKDONET.HeadlessTests;

/// <summary>UI uplift U3b in the real main window: the deck replaces both old transports at once, takes its
/// height from the page, and gives everything back when it is switched off.</summary>
[Collection("HeadlessMainWindow")]
public sealed class PlayerDeckHeadlessTests
{
    [Fact]
    public void SwitchingTheDeckOn_LeavesOneTransport_AndTheMixStageTakesItsHeightFromThePage()
    {
        HeadlessUiHost.Run(s =>
        {
            s.Reset();
            var player = s.MainVm.PlayerViewModel;
            var events = s.Provider.GetRequiredService<IEventBus>();
            try
            {
                events.Publish(new PlayerDeckChangedEvent(false, false));
                player.ClearQueue();
                s.PumpUi(10); // clears the current track a moment later
                s.Navigation.NavigateTo("Library");
                player.CurrentTrack = new PlaylistTrackViewModel(new PlaylistTrack { Id = Guid.NewGuid(), Artist = "Artist", Title = "Title" });
                player.IsPlayerVisible = true; // as pressing Play does
                s.PumpUi(15);
                Assert.True(s.MainVm.ShowBottomPlayerDrawer, $"page {s.MainVm.CurrentPageType}, zen {s.MainVm.IsZenMode}, visible {player.IsPlayerVisible}, track {player.HasCurrentTrack}");
                Assert.Equal(2, PlayButtons(s)); // top bar and bottom bar, as before
                Assert.Null(Find<PlayerDeck>(s));

                events.Publish(new PlayerDeckChangedEvent(true, false));
                s.PumpUi(15);
                var deck = Find<PlayerDeck>(s);
                Assert.NotNull(deck);
                Assert.Null(Find<HorizontalPlayerControl>(s));
                Assert.Equal(1, PlayButtons(s));

                // Restored but not opened yet: one row, and every button inside it. Opened: the seek row joins in.
                Set(player, nameof(PlayerViewModel.IsTrackOpen), false);
                s.PumpUi(10);
                Assert.True(deck!.Bounds.Height is > 40 and <= 64, $"{deck.Bounds.Height}: " + string.Join(", ", deck.GetVisualDescendants().OfType<Control>()
                    .Where(c => c.IsEffectivelyVisible && c.Bounds.Height > 40).Select(c => $"{c.GetType().Name} {c.Name} {c.Bounds.Height}")));
                AssertButtonsInside(deck);
                Set(player, nameof(PlayerViewModel.IsTrackOpen), true);
                s.PumpUi(10);
                Assert.InRange(deck.Bounds.Height, 65, 92);
                AssertButtonsInside(deck);

                // Sync on, with its tempo and a warning: the widest the row gets.
                player.IsSyncEnabled = true;
                Set(player, nameof(PlayerViewModel.SyncTempoText), "174.0");
                Set(player, nameof(PlayerViewModel.HasSyncProblem), true);
                foreach (double width in new double[] { 1500, 1240, 1200, 1190, 1000, 900 })
                {
                    deck.Width = width;
                    s.PumpUi(5);
                    AssertButtonsInside(deck);
                }
                deck.Width = double.NaN;
                player.IsSyncEnabled = false;
                s.PumpUi(5);

                var stage = deck!.GetVisualDescendants().OfType<Border>().First(b => b.Name == "MixStage");
                stage.Transitions = null;
                var page = (Control)s.MainVm.CurrentPage!;
                s.PumpUi(5);
                double before = page.Bounds.Height, deckBefore = deck.Bounds.Height;
                Assert.Equal(0, stage.Bounds.Height);

                Set(player, nameof(PlayerViewModel.IsDeckMixOpen), true);
                s.PumpUi(10);
                Assert.True(stage.Bounds.Height > 100);
                Assert.Equal(deck.Bounds.Height - deckBefore, before - page.Bounds.Height, 1);
                Assert.False(deck.GetVisualDescendants().OfType<WaveformControl>().Single().IsEffectivelyVisible); // the timeline is the waveform now
                Assert.True(deck.GetVisualDescendants().OfType<SeekLine>().Single().IsEffectivelyVisible); // seeking stays possible

                // Top bar hidden (F11): the deck has the transport, so no floating button on top of it.
                s.MainVm.IsTopCommandBarVisible = false;
                Assert.False(s.MainVm.ShowFloatingPlayButton);
                s.MainVm.IsZenMode = true;
                Assert.True(s.MainVm.ShowFloatingPlayButton);
                s.MainVm.IsZenMode = false;
                Assert.False(s.MainVm.ShowFloatingPlayButton);
                s.PumpUi(5);

                // No track: the deck keeps its place and says so. It never jumps to the top bar and back.
                player.CurrentTrack = null;
                s.PumpUi(10);
                Assert.False(player.IsTrackOpen);
                Assert.True(Find<PlayerDeck>(s)!.GetVisualDescendants().OfType<StackPanel>().First(p => p.Name == "NothingPlaying").IsEffectivelyVisible);
                Assert.Equal(1, PlayButtons(s));

                Assert.False(player.CanPlay); // nothing to start, so the button does not pretend

                // Hidden with Ctrl+P: the small transport in the top bar takes over, so music can always be stopped.
                player.IsPlayerVisible = false;
                s.PumpUi(10);
                Assert.Null(Find<PlayerDeck>(s));
                Assert.Equal(1, PlayButtons(s));
                player.IsPlayerVisible = true;

                // Cue Forge plays by itself: an empty deck would only take height from its waveform.
                s.Navigation.NavigateTo("CueForge");
                s.PumpUi(10);
                Assert.False(s.MainVm.ShowPlayerDeck || s.MainVm.ShowTopTransport);

                // Now Playing has its own controls: no second set above them.
                s.Navigation.NavigateTo("NowPlaying");
                s.PumpUi(10);
                Assert.False(s.MainVm.ShowPlayerDeck || s.MainVm.ShowTopTransport);
            }
            finally
            {
                Set(player, nameof(PlayerViewModel.IsDeckMixOpen), false);
                events.Publish(new PlayerDeckChangedEvent(true, false));
                player.CurrentTrack = null;
                s.PumpUi(5);
                s.Reset();
            }
        });
    }

    [Fact]
    public void RestoredTrack_IsNamedInTheDeck_ButNotOpenedYet()
    {
        HeadlessUiHost.Run(s =>
        {
            s.Reset();
            var player = s.MainVm.PlayerViewModel;
            var file = Path.GetTempFileName(); // restore skips tracks whose file is gone
            var track = new PlaylistTrackEntity
            {
                Id = Guid.NewGuid(), TrackUniqueHash = "deck-restored", Artist = "Sub Focus", Title = "Solar System", IsLiked = true, ResolvedFilePath = file, Loudness = -9.4,
            };
            // An old, wrong measurement (not negative): must stay "unknown", not become a volume change.
            var unmeasured = new PlaylistTrackEntity
            {
                Id = Guid.NewGuid(), TrackUniqueHash = "deck-restored-2", Artist = "Netsky", Title = "Rio", ResolvedFilePath = file, Loudness = 0.8,
            };
            try
            {
                player.ClearQueue();
                s.PumpUi(10);
                using (var db = new AppDbContext())
                {
                    db.PlaylistTracks.AddRange(track, unmeasured);
                    db.SaveChanges();
                }
                s.WaitFor(s.Provider.GetRequiredService<DatabaseService>().SaveQueueAsync(new() { (track.Id, 0, true), (unmeasured.Id, 1, false) }));
                s.WaitFor((Task)typeof(PlayerViewModel).GetMethod("LoadQueueAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(player, null)!);
                s.PumpUi(10);

                Assert.Equal("Solar System", player.TrackTitle);
                Assert.Equal("Sub Focus", player.TrackArtist);
                Assert.True(player.IsCurrentTrackLiked);
                Assert.Equal(-9.4, player.CurrentTrack!.Model.Loudness); // what Play hands to the engine
                Assert.Null(player.Queue[1].Model.Loudness);
                Assert.False(player.IsTrackOpen);
            }
            finally
            {
                player.ClearQueue();
                player.CurrentTrack = null;
                player.IsCurrentTrackLiked = false;
                s.PumpUi(10);
                using (var db = new AppDbContext()) db.PlaylistTracks.Where(t => t.Id == track.Id || t.Id == unmeasured.Id).ExecuteDelete();
                File.Delete(file);
                s.Reset();
            }
        });
    }

    private static void Set(PlayerViewModel player, string property, object value) =>
        typeof(PlayerViewModel).GetProperty(property)!.SetValue(player, value);

    private static void AssertButtonsInside(PlayerDeck deck)
    {
        foreach (var b in deck.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
        {
            var (left, top) = b.TranslatePoint(default, deck)!.Value;
            Assert.True(left >= 0 && left + b.Bounds.Width <= deck.Bounds.Width, $"{ToolTip.GetTip(b)} at {left}, {b.Bounds.Width} wide, deck {deck.Bounds.Width}");
            Assert.True(top >= 0 && top + b.Bounds.Height <= deck.Bounds.Height, $"{ToolTip.GetTip(b)} at {top}, {b.Bounds.Height} high, deck {deck.Bounds.Height}");
        }
    }

    private static T? Find<T>(HeadlessSession s) where T : Control =>
        s.Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible);

    private static int PlayButtons(HeadlessSession s) => s.Window.GetVisualDescendants().OfType<Button>()
        .Count(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, s.MainVm.PlayerViewModel.TogglePlayPauseCommand));
}
