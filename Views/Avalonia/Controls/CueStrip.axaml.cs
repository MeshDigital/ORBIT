using Avalonia.Input;
using SLSKDONET.ViewModels;
using Avalonia.Controls;

namespace SLSKDONET.Views.Avalonia.Controls;

/// <summary>Cue Forge V2: the pads and the cues without one, in one strip under the waveform.</summary>
public partial class CueStrip : UserControl
{
    public CueStrip() => InitializeComponent();

    private void OnPadContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is CueForgeViewModel vm && sender is Control { DataContext: HotCuePadInfo pad } target) CueForgePage.OpenPadMenu(vm, pad, target, e);
    }
}
