using Avalonia.Controls;
using System;
using System.Globalization;

namespace SLSKDONET.Views.Avalonia;

/// <summary>
/// Phase 6D: Home page with dashboard stats and quick actions.
/// </summary>
public partial class HomePage : UserControl
{
    public HomePage()
    {
        InitializeComponent();
    }

    public HomePage(SLSKDONET.ViewModels.HomeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    /// <summary>Below this the galaxy gets its own row: a third of the width is too little for its labels.</summary>
    internal const double GalaxyBesideDiscoverWidth = 960;

    protected override void OnPropertyChanged(global::Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != BoundsProperty || GenreCard == null) return;
        bool beside = Bounds.Width >= GalaxyBesideDiscoverWidth;
        Grid.SetColumnSpan(DiscoverPanel, beside ? 3 : 5);
        Grid.SetRow(GenreCard, beside ? 0 : 1);
        Grid.SetColumn(GenreCard, beside ? 4 : 0);
        Grid.SetColumnSpan(GenreCard, beside ? 1 : 5);
        GenreCard.Margin = new global::Avalonia.Thickness(0, beside ? 0 : 16, 0, 0);
    }

    // Home is a cached singleton page; refresh its numbers when it is shown again.
    protected override void OnAttachedToVisualTree(global::Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as SLSKDONET.ViewModels.HomeViewModel)?.OnShown();
    }
}

