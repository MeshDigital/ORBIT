using Avalonia.Controls;
using SLSKDONET.ViewModels;

namespace SLSKDONET.Views.Avalonia.Controls;

/// <summary>Cue Forge V2's bar above the waveform: the track with the mix before and after it, what meets, test and save.</summary>
public partial class CueForgeStageBar : UserControl
{
    public CueForgeStageBar()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Bar.Classes.Set("narrow", CueForgeResponsiveLayout.UseNarrowStageBar(e.NewSize.Width));
    }
}
