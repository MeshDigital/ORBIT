using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SLSKDONET.Models;
using SLSKDONET.Services;
using SLSKDONET.ViewModels;
using SLSKDONET.Views.Avalonia;
using SLSKDONET.Views.Avalonia.Controls;
using Xunit;

namespace SLSKDONET.HeadlessTests;

/// <summary>Round 3 of the design work: pages that match, and the two workspaces without cut-off parts.</summary>
[Collection("HeadlessMainWindow")]
public sealed class MatchingPagesHeadlessTests
{
    [Fact]
    public void Settings_EveryCategoryHasTheSameWidth_AndTheSearchCoversThemAll() => InWindow(1440, 900, s =>
    {
        s.Navigation.NavigateTo("Settings");
        s.PumpUi(10);
        var page = s.Window.GetVisualDescendants().OfType<SettingsPage>().Single(p => p.IsEffectivelyVisible);
        var tabs = page.FindControl<TabControl>("Tabs")!;
        var items = tabs.Items.OfType<TabItem>().ToList();
        var settings = (SettingsViewModel)page.DataContext!;
        try
        {
            foreach (var tab in items)
            {
                tabs.SelectedItem = tab;
                s.PumpUi(5);
                Assert.Equal(784, page.GetVisualDescendants().OfType<FormColumn>().Single(c => c.IsEffectivelyVisible).Bounds.Width);
            }

            tabs.SelectedIndex = 0;
            Search("reduce motion");
            Assert.Equal(new object?[] { "Appearance" }, Shown());
            Assert.Equal("Appearance", ((TabItem)tabs.SelectedItem!).Header);

            Search("rekordbox"); // the open category has nothing on it; a hidden inner section doesn't count
            Assert.DoesNotContain("Appearance", Shown());

            Search("no such setting");
            Assert.False(tabs.IsVisible);
            Assert.True(page.FindControl<Control>("NothingFound")!.IsVisible);

            Search("");
            Assert.Equal(items.Count, Shown().Length);
            Assert.True(tabs.IsVisible);
        }
        finally { Search(""); tabs.SelectedIndex = 0; }

        object?[] Shown() => items.Where(t => t.IsVisible).Select(t => t.Header).ToArray();
        void Search(string text) { settings.SettingsSearchText = text; s.PumpUi(10); }
    });

    [Fact]
    public void AutoMix_BothWaveformsFitOnALaptop() => InWindow(1440, 900, s =>
    {
        s.Navigation.NavigateTo("FlowBuilder");
        s.PumpUi(10);
        var view = s.Window.GetVisualDescendants().OfType<FlowBuilderView>().First(v => v.IsEffectivelyVisible);
        var vm = (FlowBuilderViewModel)view.DataContext!;
        var (open, editing) = (vm.IsTransitionEditorOpen, vm.MixTransitionVm.IsCueEditMode);
        var cards = new[] { "A", "B" }.Select(t => new FlowTrackCardViewModel(new PlaylistTrack { Title = t, Artist = "x", BPM = 174 }, () => { }, () => { }, () => { })).ToList();
        try
        {
            foreach (var card in cards) vm.Tracks.Add(card);
            vm.IsTransitionEditorOpen = true;
            vm.MixTransitionVm.IsCueEditMode = false; // editing cues adds a row of tools per deck
            s.PumpUi(10);
            var panel = view.GetVisualDescendants().OfType<FlowTransitionEditorPanel>().First();
            var decks = panel.FindControl<ScrollViewer>("Decks")!;
            var waveforms = decks.GetVisualDescendants().OfType<WaveformControl>().Where(w => w.IsEffectivelyVisible).ToList();
            Assert.Equal(2, waveforms.Count);
            foreach (var w in waveforms)
            {
                var bottom = w.TranslatePoint(new Point(0, w.Bounds.Height), decks)!.Value.Y;
                Assert.True(bottom <= decks.Bounds.Height, $"waveform ends at {bottom}, the area at {decks.Bounds.Height}");
            }
        }
        finally
        {
            (vm.IsTransitionEditorOpen, vm.MixTransitionVm.IsCueEditMode) = (open, editing);
            foreach (var card in cards) vm.Tracks.Remove(card);
        }
    });

    [Fact]
    public void DroppingALibraryRowOnThePlayer_QueuesIt() => InWindow(1440, 900, s =>
    {
        var player = s.MainVm.PlayerViewModel;
        var deck = s.Window.GetVisualDescendants().OfType<PlayerDeck>().First();
        var track = new PlaylistTrackViewModel(new PlaylistTrack { Id = Guid.NewGuid(), Artist = "x", Title = "dropped" });
        var data = new DataObject();
        data.Set(DragContext.LibraryRowFormat, track);
        try
        {
            deck.RaiseEvent(new DragEventArgs(DragDrop.DropEvent, data, deck, new Point(10, 10), KeyModifiers.None));
            s.PumpUi(5);
            Assert.Contains(player.Queue, t => t.Title == "dropped");
        }
        finally { player.ClearQueueCommand.Execute(null); s.PumpUi(5); }
    });

    private static void InWindow(double width, double height, Action<HeadlessSession> test) => HeadlessUiHost.Run(s =>
    {
        s.Reset();
        var (w, h) = (s.Window.Width, s.Window.Height);
        (s.Window.Width, s.Window.Height) = (width, height);
        s.PumpUi(10);
        try { test(s); }
        finally { (s.Window.Width, s.Window.Height) = (w, h); s.PumpUi(10); s.Reset(); }
    });
}
