using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SLSKDONET.ViewModels;

namespace SLSKDONET.Views.Avalonia.Dialogs;

/// <summary>"Send to Rekordbox": starts comparing when it opens; everything else is in <see cref="RekordboxSendViewModel"/>.</summary>
public partial class RekordboxSendDialog : Window
{
    public RekordboxSendDialog()
    {
        InitializeComponent();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is RekordboxSendViewModel vm) _ = vm.LoadAsync(); // never throws: it shows the problem itself
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
