using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SLSKDONET.Views.Avalonia.Controls;

/// <summary>
/// Cue Forge's waveform area. Three children: the edited track's lane, the other track's lane, and both tracks as
/// one overlapping waveform. Closed (<see cref="Fold"/> 0) shows the last, open (1) the two lanes; in between the
/// lanes swing out of the overlay in 3D. Without a mix (<see cref="IsSplit"/> false) the first child has it all.
/// The movement itself is in Themes/Motion.axaml, so "Reduce motion" switches it off.
/// </summary>
public sealed class FoldingStage : Panel
{
    private const double Gap = 4, SwingDegrees = 38, TiltDegrees = 2.5, Depth = 1400;

    public static readonly StyledProperty<bool> IsSplitProperty = AvaloniaProperty.Register<FoldingStage, bool>(nameof(IsSplit));
    /// <summary>There is a second track.</summary>
    public bool IsSplit { get => GetValue(IsSplitProperty); set => SetValue(IsSplitProperty, value); }

    public static readonly StyledProperty<double> FoldProperty = AvaloniaProperty.Register<FoldingStage, double>(nameof(Fold), 1);
    /// <summary>0 closed, 1 open.</summary>
    public double Fold { get => GetValue(FoldProperty); set => SetValue(FoldProperty, value); }

    public static readonly StyledProperty<bool> EditedIsLowerProperty = AvaloniaProperty.Register<FoldingStage, bool>(nameof(EditedIsLower));
    /// <summary>The edited track comes in, so it is the lower lane.</summary>
    public bool EditedIsLower { get => GetValue(EditedIsLowerProperty); set => SetValue(EditedIsLowerProperty, value); }

    public static readonly StyledProperty<double> TiltXProperty = AvaloniaProperty.Register<FoldingStage, double>(nameof(TiltX));
    /// <summary>The closed waveform leans towards the pointer: -1 (left) to 1 (right).</summary>
    public double TiltX { get => GetValue(TiltXProperty); set => SetValue(TiltXProperty, value); }

    public static readonly StyledProperty<double> TiltYProperty = AvaloniaProperty.Register<FoldingStage, double>(nameof(TiltY));
    public double TiltY { get => GetValue(TiltYProperty); set => SetValue(TiltYProperty, value); }

    private readonly Rotate3DTransform _editedSwing = new(), _partnerSwing = new(), _overlayTilt = new();
    private readonly TranslateTransform _editedSlide = new(), _partnerSlide = new();
    private readonly TransformGroup _editedMove, _partnerMove;

    static FoldingStage()
    {
        AffectsArrange<FoldingStage>(IsSplitProperty, EditedIsLowerProperty);
        AffectsMeasure<FoldingStage>(IsSplitProperty);
    }

    public FoldingStage()
    {
        _editedMove = new TransformGroup { Children = { _editedSwing, _editedSlide } };
        _partnerMove = new TransformGroup { Children = { _partnerSwing, _partnerSlide } };
    }

    private Control? Edited => Children.Count > 0 ? Children[0] : null;
    private Control? Partner => Children.Count > 1 ? Children[1] : null;
    private Control? Closed => Children.Count > 2 ? Children[2] : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FoldProperty || change.Property == IsSplitProperty || change.Property == EditedIsLowerProperty) Pose();
        else if (change.Property == TiltXProperty || change.Property == TiltYProperty) Tilt();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Pose();
    }

    /// <summary>The edited lane also has the vocals, lyrics and zoom row, so it gets a little more of the height.</summary>
    private const double EditedExtra = 24;
    private static Size LaneSize(Size size, bool edited) =>
        size.WithHeight(Math.Max(0, (size.Height - Gap) / 2 + (size.Height < 200 ? 0 : edited ? EditedExtra : -EditedExtra)));

    protected override Size MeasureOverride(Size availableSize)
    {
        Edited?.Measure(IsSplit ? LaneSize(availableSize, edited: true) : availableSize);
        Partner?.Measure(LaneSize(availableSize, edited: false));
        Closed?.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Rect Lane(bool edited)
        {
            var size = LaneSize(finalSize, edited);
            return new Rect(new Point(0, edited == EditedIsLower ? finalSize.Height - size.Height : 0), size);
        }
        Edited?.Arrange(IsSplit ? Lane(edited: true) : new Rect(finalSize));
        Partner?.Arrange(Lane(edited: false));
        Closed?.Arrange(new Rect(finalSize));
        Pose();
        return finalSize;
    }

    /// <summary>Puts everything where it is at this moment of the movement. Only transforms and opacity change, so a
    /// frame costs no layout; at rest there is no transform at all.</summary>
    private void Pose()
    {
        double fold = IsSplit ? Math.Clamp(Fold, 0, 1) : 1;
        bool resting = fold is <= 0.001 or >= 0.999;
        if (Edited is { } edited)
        {
            Place(edited, _editedMove, _editedSwing, _editedSlide, fold, resting, upper: !EditedIsLower);
            edited.IsVisible = fold > 0.001;
        }
        if (Partner is { } partner)
        {
            Place(partner, _partnerMove, _partnerSwing, _partnerSlide, fold, resting, upper: EditedIsLower);
            partner.IsVisible = IsSplit && fold > 0.001;
        }
        if (Closed is { } closed)
        {
            closed.IsVisible = IsSplit && fold < 0.999;
            closed.Opacity = 1 - fold;
            closed.IsHitTestVisible = fold <= 0.001;
        }
    }

    private void Place(Control lane, TransformGroup move, Rotate3DTransform swing, TranslateTransform slide, double fold, bool resting, bool upper)
    {
        lane.IsHitTestVisible = fold >= 0.999;
        if (resting)
        {
            lane.RenderTransform = null;
            lane.Opacity = 1;
            return;
        }
        swing.Depth = Depth;
        swing.AngleX = (upper ? 1 : -1) * SwingDegrees * Math.Sin(Math.PI * fold);
        slide.Y = (upper ? 1 : -1) * (1 - fold) * (Bounds.Height + Gap) / 4; // from the middle, where the overlay is
        lane.Opacity = Math.Min(1, fold * 1.6);
        lane.RenderTransform = move;
    }

    private void Tilt()
    {
        if (Closed is not { } closed) return;
        if (Math.Abs(TiltX) < 0.005 && Math.Abs(TiltY) < 0.005) { closed.RenderTransform = null; return; }
        _overlayTilt.Depth = Depth;
        _overlayTilt.AngleY = TiltX * TiltDegrees;
        _overlayTilt.AngleX = -TiltY * TiltDegrees;
        closed.RenderTransform = _overlayTilt;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        // Flat while it is dragged on or opening, so what you grab stays under the pointer.
        bool lean = IsSplit && Fold <= 0.001 && Motion.GetIsOn(this) && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Bounds is { Width: > 0, Height: > 0 };
        TiltX = lean ? Math.Clamp(p.X / Bounds.Width * 2 - 1, -1, 1) : 0;
        TiltY = lean ? Math.Clamp(p.Y / Bounds.Height * 2 - 1, -1, 1) : 0;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        TiltX = TiltY = 0;
    }
}
