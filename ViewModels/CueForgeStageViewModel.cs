using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ReactiveUI;

namespace SLSKDONET.ViewModels;

/// <summary>The tool tabs below the stage.</summary>
public enum CueForgeTool { Mix, Cues, Grid, Loop, Layers }

/// <summary>How a mix deck is shown beside the edited track: the same time scale, and one place where both meet.</summary>
public interface IMixLane
{
    double Zoom { get; set; }
    double Scroll { get; set; }
    double MinZoom { get; }
    double MaxZoom { get; }
    double? MeetSeconds { get; }
    /// <summary>One switch for both tracks: they share one view.</summary>
    bool FollowsPlayhead { get; set; }
    /// <summary>The edited track shows the mix test and moves the view.</summary>
    bool LeadsTest { get; }
    void MeetAt(double seconds);
    void StartAt(double seconds);
}

/// <summary>
/// Cue Forge V2: the open track with the mix before or after it, on one page. Closed, the two tracks are one
/// overlapping waveform; opened for editing they are two lanes on one time scale. The edited track's lane is Cue
/// Forge's own waveform with all its tools; the other track is a deck of the transition editor
/// (<see cref="MixTransitionViewModel"/>), whose deck for the edited track only mirrors the cues on this page.
/// </summary>
public sealed class CueForgeStageViewModel : ReactiveObject, IMixLane, IDisposable
{
    private readonly CueForgeViewModel _host;
    private readonly CueForgeTransitionsViewModel _transitions;
    private readonly ILogger _logger;
    private readonly CompositeDisposable _disposables = new();
    private readonly SerialDisposable _pairSubscriptions = new();
    private MixTransitionViewModel? _editor;
    private bool _mirroring;
    private double _meet;
    private (string Key, double Source, double Target) _measured = ("", 0, 0);
    private (bool Outgoing, double From, double To)? _followed;

    public CueForgeStageViewModel(CueForgeViewModel host, CueForgeTransitionsViewModel transitions, ILogger logger)
    {
        (_host, _transitions, _logger) = (host, transitions, logger);
        _disposables.Add(_pairSubscriptions);
        var hasPair = this.WhenAnyValue(x => x.HasPair);
        MixBeforeCommand = ReactiveCommand.CreateFromTask(() => OpenSideAsync(before: true), this.WhenAnyValue(x => x.HasBefore));
        MixAfterCommand = ReactiveCommand.CreateFromTask(() => OpenSideAsync(before: false), this.WhenAnyValue(x => x.HasAfter));
        EditCommand = ReactiveCommand.Create(Open, hasPair);
        SaveMixCommand = ReactiveCommand.CreateFromTask(async () => { if (await SaveAsync() && !_oneTrack) IsOpen = false; }, hasPair);
        TestMixCommand = ReactiveCommand.Create(ToggleTest, hasPair);
        UndoCommand = ReactiveCommand.Create(Undo);
        CloseCommand = ReactiveCommand.Create(() => { IsOpen = false; });
        ShowWholeMixCommand = ReactiveCommand.Create(ShowWholeMix);
        foreach (var command in new[] { MixBeforeCommand, MixAfterCommand, EditCommand, SaveMixCommand, TestMixCommand, UndoCommand, CloseCommand, ShowWholeMixCommand })
            _disposables.Add(command.ThrownExceptions.Subscribe(ex => Failed(ex)));
        _transitions.PropertyChanged += OnTransitionsChanged;
        _transitions.ItemsChanged += OnItemsChanged;
        _host.PropertyChanged += OnHostChanged;
        _host.Session.PropertyChanged += OnHostSessionChanged;
        _host.Session.CueMoved += OnHostCueMoved;
    }

    // ── On or off ─────────────────────────────────────────────────────────

    private bool _isEnabled;
    /// <summary>The new Cue Forge; off is the classic one with its Cues | Mix switch.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            if (value && _transitions.IsMixView) _transitions.IsCuesView = true;
            _transitions.InStage = value;
            this.RaiseAndSetIfChanged(ref _isEnabled, value);
            if (value) { if (_host.IsGridTab) _host.IsCueTab = true; _ = SyncAsync(); }
            else { _isOpen = false; Tool = CueForgeTool.Mix; Detach(); }
            RaiseAll();
            EnabledChanged?.Invoke(value);
        }
    }

    /// <summary>The user switched; the host remembers it.</summary>
    internal Action<bool>? EnabledChanged { get; set; }

    // ── One track or both ─────────────────────────────────────────────────

    private bool _oneTrack;
    /// <summary>Only the open track's waveform, with all its tools side by side.</summary>
    public bool ShowsOneTrack => _oneTrack;

    /// <summary>The user chose one waveform or both; the host remembers it.</summary>
    internal Action<bool>? OneTrackChanged { get; set; }
    internal void StartWithOneTrack(bool on) => _oneTrack = on;

    /// <summary>The two lanes are shown together, on one time scale.</summary>
    public bool IsLinked => HasPair && !_oneTrack;

    /// <summary>All tools at once instead of behind tabs: for one waveform, and for a track that has nothing to mix with.</summary>
    public bool ShowsBoard => IsEnabled && (_oneTrack || (_before == null && _after == null));
    public bool ShowsTabs => IsEnabled && !ShowsBoard;

    public string OutgoingTitle => HasPair ? _editor!.OutgoingTrack?.Title ?? "" : "";
    public string IncomingTitle => HasPair ? _editor!.IncomingTrack?.Title ?? "" : "";

    /// <summary>Both tracks as one waveform.</summary>
    public bool ShowsOverlap { get => HasPair && IsClosed; set { if (value) { SetOneTrack(false); IsOpen = false; } } }
    /// <summary>Both tracks, each on its own lane.</summary>
    public bool ShowsBoth { get => HasPair && !_oneTrack && IsOpen; set { if (value) { SetOneTrack(false); Open(); } } }
    public bool ShowsOutgoingOnly { get => _oneTrack && EditsOutgoing; set { if (value) _ = ShowOnlyAsync(outgoing: true); } }
    public bool ShowsIncomingOnly { get => _oneTrack && EditsIncoming; set { if (value) _ = ShowOnlyAsync(outgoing: false); } }

    private void SetOneTrack(bool on)
    {
        if (_oneTrack == on) return;
        _oneTrack = on;
        _partnerActive = false;
        if (on)
        {
            Partner?.Stop();
            (_host.WaveformZoom, _host.WaveformScroll) = (1, 0); // the whole track; zoom in from there
        }
        else ShowWholeMix();
        RaiseAll();
        OneTrackChanged?.Invoke(on);
    }

    /// <summary>Shows one track of the mix by itself. The other one is opened as Cue Forge's track, so every tool works on it.</summary>
    public async Task ShowOnlyAsync(bool outgoing)
    {
        try
        {
            if (!HasPair) return;
            var track = outgoing ? _editor!.OutgoingTrack : _editor!.IncomingTrack;
            if (outgoing != EditsOutgoing && track is not null)
            {
                await _editor.FlushCueEditsAsync();
                if (Partner is { Session.IsDirty: true } other) { Say(other.Session.StatusText); RaiseSides(); return; }
                _wantsBefore = !outgoing; // the same mix, seen from its other track
                SetOneTrack(true);
                await _host.LoadTrackAsync(track.GlobalId, track.Title, track.Artist);
                RaiseSides(); // it stays on this track when its cues couldn't be saved
            }
            else SetOneTrack(true);
        }
        catch (Exception ex) { Failed(ex); }
    }

    // ── Which mix ─────────────────────────────────────────────────────────

    /// <summary>The transition editor behind the stage, once a pair of the open track is loaded.</summary>
    public MixTransitionViewModel? Editor => HasPair ? _editor : null;

    /// <summary>The open track and a neighbour are loaded.</summary>
    public bool HasPair => IsEnabled && _editor is { HasLoadedPair: true } && (EditsOutgoing || EditsIncoming);
    public bool HasNoPair => IsEnabled && !HasPair;

    private static bool Same(string? a, string? b) => a is { Length: > 0 } && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private bool EditsOutgoing => Same(_editor?.OutgoingEditor.Session.TrackHash, _host.TrackHash);
    private bool EditsIncoming => Same(_editor?.IncomingEditor.Session.TrackHash, _host.TrackHash);

    private bool _wantsBefore;
    /// <summary>The mix into the open track is shown (it is the lower lane then).</summary>
    public bool IsBefore => HasPair && !EditsOutgoing;
    public bool IsAfter => HasPair && EditsOutgoing;
    public MixDeckViewModel? Partner => !HasPair ? null : IsBefore ? _editor!.OutgoingDeck : _editor!.IncomingDeck;
    private MixDeckViewModel? Mirror => !HasPair ? null : IsBefore ? _editor!.IncomingDeck : _editor!.OutgoingDeck;

    /// <summary>The open pair ends in the open track (its cues may still be loading).</summary>
    private bool ShowsBefore => !_transitions.PairLeaves(_host.TrackHash);

    private CueBrowserItem? _before, _after;
    public bool HasBefore => _before != null;
    public bool HasAfter => _after != null;
    public string BeforeTitle => _before?.Title ?? "First track";
    public string AfterTitle => _after?.Title ?? "Last track";
    /// <summary>Why there is nothing to mix with.</summary>
    public string EmptyText => _before == null && _after == null
        ? "Pick a playlist in the track list to mix this track with the one before or after it."
        : _isOpening ? "Loading the mix…" : "This mix couldn't be loaded. Pick Mix before or Mix after to try again.";

    public ReactiveCommand<Unit, Unit> MixBeforeCommand { get; }
    public ReactiveCommand<Unit, Unit> MixAfterCommand { get; }

    internal void ShowAfterNext() => _wantsBefore = false;

    private bool _isOpening;
    private int _sync;

    /// <summary>Follows the open track: the pair you were on when it is part of it, else the mix after it (or before).</summary>
    private async Task SyncAsync(bool newTrack = false)
    {
        try { await FollowTrackAsync(newTrack); }
        catch (Exception ex) { Failed(ex); }
    }

    private async Task FollowTrackAsync(bool newTrack)
    {
        if (!IsEnabled) return;
        (_before, _after) = _transitions.NeighboursOf(_host.TrackHash);
        RaiseSides();
        // A track you go to shows the side you were looking at; a mix you opened yourself stays.
        bool before = _after == null || (_wantsBefore && _before != null);
        if (_host.TrackHash == null || (_transitions.PairHas(_host.TrackHash) && (!newTrack || _before == null && _after == null || before == ShowsBefore))) { OnPair(); return; }
        if (_before == null && _after == null) { Detach(); RaiseAll(); return; }
        await OpenSideAsync(before, chosen: false);
    }

    private async Task OpenSideAsync(bool before, bool chosen = true)
    {
        if (_host.TrackHash is not { } hash) return;
        if (chosen) _wantsBefore = before;
        int sync = ++_sync;
        _isOpening = true;
        this.RaisePropertyChanged(nameof(EmptyText));
        try { await _transitions.OpenSideAsync(hash, before); }
        finally { if (sync == _sync) _isOpening = false; }
        OnPair();
    }

    private void OnPair()
    {
        if (!IsEnabled || _transitions.Inspector is not { } editor) { RaiseAll(); return; }
        if (!ReferenceEquals(_editor, editor))
        {
            Detach();
            _editor = editor;
            editor.PropertyChanged += OnEditorChanged;
            editor.CueMoveFollower = FollowCue;
        }
        AttachPair();
        RaiseAll();
    }

    private string _pairKey = "";

    private void AttachPair()
    {
        if (!HasPair) { ReleaseLanes(); return; }
        string key = $"{_editor!.OutgoingTrack?.Id}|{_editor.IncomingTrack?.Id}|{IsBefore}";
        bool fresh = key != _pairKey;
        _pairKey = key;
        Partner!.Lane = this;
        Mirror!.Lane = null;
        _editor.InStage = true;
        _editor.TrackHostUndo(_host.Session);
        if (fresh)
        {
            _measured = ("", 0, 0);
            _followed = null;
            _partnerActive = false;
            var mirror = Mirror.Session;
            // The transition editor can edit "its" copy too (a missing drop, the cue strip): those edits belong here.
            _pairSubscriptions.Disposable = mirror.WhenAnyValue(s => s.IsDirty).Where(d => d && !_mirroring)
                .ObserveOn(RxApp.MainThreadScheduler).Subscribe(_ => AdoptMirror(mirror));
        }
        PushCues();
        PushGrid();
        PushPlayhead();
        Measure();
        if (fresh && !_oneTrack) ShowWholeMix();
    }

    private void ReleaseLanes()
    {
        _pairKey = "";
        _pairSubscriptions.Disposable = null;
        if (_editor == null) return;
        _editor.OutgoingDeck.Lane = _editor.IncomingDeck.Lane = null;
        _editor.TrackHostUndo(null);
    }

    private void Detach()
    {
        ReleaseLanes();
        if (_editor == null) return;
        if (_editor.IsPlaying) _editor.PauseCommand.Execute().Subscribe();
        _editor.PropertyChanged -= OnEditorChanged;
        _editor.CueMoveFollower = null;
        _editor.InStage = false;
        _editor = null;
    }

    // ── One set of cues for the open track ────────────────────────────────

    private void PushCues()
    {
        if (_mirroring || Mirror is not { } mirror || !Same(_host.Session.TrackHash, mirror.Session.TrackHash)) return;
        _mirroring = true;
        try { mirror.Session.MirrorFrom(_host.Session); }
        finally { _mirroring = false; }
    }

    private void AdoptMirror(CueEditorSession mirror)
    {
        if (!ReferenceEquals(mirror, Mirror?.Session) || !mirror.IsDirty || !Same(_host.Session.TrackHash, mirror.TrackHash)) return;
        _host.Session.AdoptEdits(mirror, mirror.StatusText); // its new revision comes back through PushCues, and clears the mirror
    }

    private void PushGrid()
    {
        if (!HasPair || !Same(_host.Session.TrackHash, _host.TrackHash)) return;
        _editor!.SetDeckGrid(EditsOutgoing, _host.GridBpm, _host.GridOffset);
    }

    private void PushPlayhead()
    {
        if (Mirror is { } mirror && !mirror.IsPlaying) mirror.ShowPlayhead(_host.CurrentPlayPosition);
    }

    // ── Open and closed ───────────────────────────────────────────────────

    private bool _isOpen;
    /// <summary>Two lanes for editing; closed is one overlapping waveform.</summary>
    public bool IsOpen
    {
        get => _isOpen || _oneTrack || !HasPair; // a track on its own is always open
        set
        {
            if (_isOpen == value) return;
            if (value && !_oneTrack) ShowWholeMix(); // the lanes take over exactly what the overlay shows
            _isOpen = value;
            if (!value)
            {
                _partnerActive = false;
                Partner?.Stop();
                if (Tool != CueForgeTool.Mix) Tool = CueForgeTool.Mix;
            }
            RaiseOpen();
        }
    }

    public bool IsClosed => !IsOpen;
    /// <summary>You are working on this mix: the player's next track must not take it away.</summary>
    public bool IsEditing => HasPair && (_isOpen || HasUnsavedChanges);
    /// <summary>What the stage animates between: 0 closed, 1 open.</summary>
    public double Fold => IsOpen ? 1 : 0;
    /// <summary>The classic page's parts that belong to the open track alone.</summary>
    public bool ShowsTrackTools => !IsEnabled || IsOpen;

    public void Open() => IsOpen = true;

    /// <summary>Opens the lanes with a cue of the overlay selected (its shared time and side), or just opens them.</summary>
    public void OpenAt((double Seconds, bool Outgoing)? cue)
    {
        Open();
        if (cue is not { } at || Editor?.Overlay is not { } mix) return;
        bool own = at.Outgoing == EditsOutgoing;
        var session = own ? _host.Session : Partner!.Session;
        session.SelectedCue = session.Cues.MinBy(c => Math.Abs((at.Outgoing ? mix.OutgoingSharedTime(c.Timestamp) : (c.Timestamp - mix.TargetTrigger) / mix.IncomingRate) - at.Seconds));
        IsPartnerActive = !own;
    }

    /// <summary>Close and "whole mix" are about the two lanes.</summary>
    public bool OffersClose => IsLinked && IsOpen;

    public ReactiveCommand<Unit, Unit> EditCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveMixCommand { get; }
    public ReactiveCommand<Unit, Unit> TestMixCommand { get; }
    public ReactiveCommand<Unit, Unit> UndoCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowWholeMixCommand { get; }

    /// <summary>The main button: edit while closed and saved, else save.</summary>
    public bool OffersEdit => IsClosed && !HasUnsavedChanges;

    /// <summary>Name, type, pad, colour and loop of the chosen cue of either track, in the Mix tab.</summary>
    public bool ShowsCueDetails
    {
        get => HasPair && _editor!.IsCueEditMode;
        set { if (HasPair) { _editor!.IsCueEditMode = value; if (value) { ShowsBoth = true; Tool = CueForgeTool.Mix; Open(); } this.RaisePropertyChanged(); } }
    }

    /// <summary>The meeting place on the overlay's timeline.</summary>
    public double? MeetSeconds => HasPair ? _meet : null;

    /// <summary>Saves both tracks' cues and the mix. False when something couldn't be saved; the reason is on the page.</summary>
    public async Task<bool> SaveAsync()
    {
        if (Editor is not { } editor) return !_host.Session.IsDirty || await _host.Session.SaveAsync();
        if (_host.Session.IsDirty && !await _host.Session.SaveAsync()) { Say(_host.Session.StatusText); return false; }
        await editor.FlushCueEditsAsync();
        if (Partner!.Session.IsDirty) { Say(Partner.Session.StatusText); return false; }
        if (editor.IsSaveBlocked) { Say(editor.SaveBlockedReason ?? ""); return false; }
        await editor.SaveCommand.Execute();
        RaiseState();
        return editor.IsSavedAndClean;
    }

    private void Failed(Exception ex)
    {
        _logger.LogError(ex, "CueForge: a mix action failed");
        Say($"That didn't work: {ex.Message}");
        _host.Session.SetStatus($"That didn't work: {ex.Message}", isError: true);
    }

    private void Say(string text) { if (_editor != null) _editor.StatusMessage = text; }

    private void ToggleTest()
    {
        if (Editor is not { } editor) return;
        if (!editor.IsPlaying) _host.StopForMixTest();
        editor.TogglePreviewCommand.Execute().Subscribe(_ => { }, ex => _logger.LogWarning(ex, "CueForge: the mix test failed"));
    }

    /// <summary>The last change, whatever it was: a cue on either track, the grid, or where they meet.</summary>
    public void Undo()
    {
        if (Editor?.UndoLastEdit() == true) return;
        if (_host.Session.CanUndo) _host.Session.UndoCommand.Execute().Subscribe();
    }

    // ── Tool tabs ─────────────────────────────────────────────────────────

    private CueForgeTool _tool;
    public CueForgeTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            _tool = value;
            foreach (var name in new[] { nameof(Tool), nameof(IsMixTool), nameof(IsCuesTool), nameof(IsGridTool), nameof(IsLoopTool), nameof(IsLayersTool) })
                this.RaisePropertyChanged(name);
            if (value != CueForgeTool.Mix && IsEnabled) Open(); // these work on the track itself
            RaiseMeeting();
        }
    }

    public bool IsMixTool { get => Tool == CueForgeTool.Mix; set { if (value) Tool = CueForgeTool.Mix; } }
    public bool IsCuesTool { get => Tool == CueForgeTool.Cues; set { if (value) Tool = CueForgeTool.Cues; } }
    public bool IsGridTool { get => Tool == CueForgeTool.Grid; set { if (value) Tool = CueForgeTool.Grid; } }
    public bool IsLoopTool { get => Tool == CueForgeTool.Loop; set { if (value) Tool = CueForgeTool.Loop; } }
    public bool IsLayersTool { get => Tool == CueForgeTool.Layers; set { if (value) Tool = CueForgeTool.Layers; } }

    // ── Where they meet ───────────────────────────────────────────────────

    /// <summary>The Mix tab arranges the open track: the grip on the line slides it, a click on a cue makes the tracks meet there.
    /// On the other tabs its waveform works as it always did.</summary>
    public bool ArrangesTrack => IsLinked && IsMixTool;

    /// <summary>The open track's moment on the meeting line.</summary>
    public double? TrackMeetSeconds => HasPair ? MeetOf(outgoing: EditsOutgoing) : null;
    public double? TrackMixStart => !HasPair ? null : EditsOutgoing ? _editor!.EffectiveSourceTriggerSeconds : _editor!.TargetTriggerSeconds;
    public double TrackMixEnd => !HasPair ? 0 : EditsOutgoing ? _editor!.OutgoingRegionEndSeconds : _editor!.IncomingRegionEndSeconds;
    public Engine.Transitions.HoldLoopSpan? TrackMixLoop => IsAfter ? _editor!.LoopSpan : null;

    private double? MeetOf(bool outgoing) => _editor?.Overlay is not { } mix ? null : outgoing ? mix.OutgoingTrackTime(_meet) : mix.IncomingTrackTime(_meet);

    /// <summary>"Night Vision's Drop 2 meets Chase The Light's Drop 1".</summary>
    public string MeetingText
    {
        get
        {
            if (!HasPair || MeetOf(true) is not { } a || MeetOf(false) is not { } b) return "";
            return $"{_editor!.OutgoingTrack?.Title}'s {MixMeeting.Name(_editor.OutgoingDeck.Session.Cues, a)} meets "
                 + $"{_editor.IncomingTrack?.Title}'s {MixMeeting.Name(_editor.IncomingDeck.Session.Cues, b)}";
        }
    }

    public bool HasUnsavedChanges => HasPair && (_editor!.IsDirty || _host.Session.IsDirty || Partner!.Session.IsDirty);
    public string StateText => !HasPair ? "" : (HasUnsavedChanges ? "Unsaved changes" : _editor!.SaveStateText)
        + (IsClosed ? " · click a cue to edit" : ArrangesTrack ? " · drag the handle or click a cue to set where they meet" : "");

    /// <summary>A cue on the open track's waveform was clicked in the Mix tab.</summary>
    public void MeetTrackAt(double seconds) => MeetAt(EditsOutgoing, seconds);

    /// <summary>The open track was dragged under the meeting line: the view goes along, so nothing jumps.</summary>
    public void TrackDropped(double seconds)
    {
        if (TrackMeetSeconds is not { } was) return;
        MeetAt(EditsOutgoing, seconds);
        if (TrackMeetSeconds is { } now && _host.TrackDuration > 0) _host.WaveformScroll += (now - was) / _host.TrackDuration;
    }

    /// <summary>The start handle on the open track.</summary>
    public void StartTrackAt(double seconds) => StartAt(EditsOutgoing, seconds);

    private void MeetAt(bool isOutgoing, double seconds)
    {
        if (Editor?.Overlay is not { } mix) return;
        Move(MixMeeting.MeetAt(mix, _meet, isOutgoing, seconds));
        _editor!.StatusMessage = $"{MeetingText} · Ctrl+Z to undo";
    }

    private void StartAt(bool isOutgoing, double seconds)
    {
        if (Editor?.Overlay is not { } mix) return;
        Move(MixMeeting.StartAt(mix, _meet, isOutgoing, seconds));
        _editor!.StatusMessage = Editor.Overlay is { } now
            ? $"The mix starts {TransitionOverlayModel.DescribeBars(_meet / now.BarSeconds)} before the tracks meet · Ctrl+Z to undo" : "";
    }

    private bool _moving;

    private void Move((double Source, double Target, double Meet) to, bool undoable = true)
    {
        _moving = true;
        try { _editor!.SetMixPoints(to.Source, to.Target, undoable); }
        finally { _moving = false; }
        _meet = to.Meet;
        RememberMeasure();
        RaiseMeeting();
    }

    /// <summary>The cue the tracks meet on was moved: the mix goes with it.</summary>
    private bool FollowCue(bool isOutgoing, double from, double to)
    {
        if (Editor?.Overlay is not { } mix || MeetOf(isOutgoing) is not { } at) return false;
        if (Math.Abs(at - from) >= 0.01) return true; // another cue: the mix stays where it is
        Move(MixMeeting.MeetAt(mix, _meet, isOutgoing, to), undoable: false);
        _followed = (isOutgoing, from, to);
        return true;
    }

    /// <summary>…and back, when that move is undone (or on again, when it is redone).</summary>
    private void FollowUndoneMove()
    {
        if (_followed is not { } move || Editor?.Overlay is not { } mix || MeetOf(move.Outgoing) is not { } at) return;
        var cues = (move.Outgoing ? _editor!.OutgoingDeck : _editor!.IncomingDeck).Session.Cues;
        double other = Math.Abs(at - move.To) < 0.01 ? move.From : Math.Abs(at - move.From) < 0.01 ? move.To : double.NaN;
        if (double.IsNaN(other) || MixMeeting.CueOn(cues, at) != null || MixMeeting.CueOn(cues, other) == null) return;
        Move(MixMeeting.MeetAt(mix, _meet, move.Outgoing, other), undoable: false);
    }

    private string MeasureKey => string.Create(CultureInfo.InvariantCulture, $"{_pairKey}|{_editor!.SelectedPreset}|{_editor.Overlay?.WindowSeconds:F3}");
    private void RememberMeasure() { if (_editor?.Overlay is { } mix) _measured = (MeasureKey, mix.SourceTrigger, mix.TargetTrigger); }

    /// <summary>Where the mix meets now. A place you chose stays while both tracks keep theirs; a new plan is read again.</summary>
    private void Measure()
    {
        if (_moving || !HasPair || _editor!.Overlay is not { } mix) return;
        var (key, source, target) = _measured;
        bool sameMix = key == MeasureKey, samePoints = Math.Abs(source - mix.SourceTrigger) < 1e-6 && Math.Abs(target - mix.TargetTrigger) < 1e-6;
        var a = _editor.OutgoingDeck.Session.Cues;
        var b = _editor.IncomingDeck.Session.Cues;
        bool newPair = !key.StartsWith(_pairKey + "|", StringComparison.Ordinal) || _pairKey.Length == 0;
        if (newPair || (!sameMix && !samePoints)) _meet = MixMeeting.Find(mix, a, b);
        else if (!samePoints) _meet = MixMeeting.FindDrops(mix, a, b) ?? _meet;
        else if (!sameMix && (MixMeeting.CueOn(a, mix.OutgoingTrackTime(_meet)) == null || MixMeeting.CueOn(b, mix.IncomingTrackTime(_meet)) == null))
            _meet = MixMeeting.Find(mix, a, b);
        RememberMeasure();
        RaiseMeeting();
    }

    // ── One time scale ────────────────────────────────────────────────────

    private (double Duration, double Trigger, double Rate) Of(bool outgoing) => _editor?.Overlay is not { } mix ? default
        : outgoing ? (outgoing == EditsOutgoing ? _host.TrackDuration : _editor.OutgoingDurationSeconds, mix.SourceTrigger, mix.OutgoingRate)
                   : (outgoing == EditsOutgoing ? _host.TrackDuration : _editor.IncomingDurationSeconds, mix.TargetTrigger, mix.IncomingRate);

    private double PartnerZoomAt(double trackZoom)
    {
        var (own, other) = (Of(EditsOutgoing), Of(!EditsOutgoing));
        return own.Duration <= 0 || other.Duration <= 0 ? 1 : other.Duration / other.Rate / (own.Duration / own.Rate) * trackZoom;
    }

    double IMixLane.MinZoom => PartnerZoomAt(CueForgeGrid.MinZoom);
    double IMixLane.MaxZoom => PartnerZoomAt(_host.MaxZoomLevel);

    double IMixLane.Zoom
    {
        get => PartnerZoomAt(_host.WaveformZoom);
        set { if (PartnerZoomAt(1) is > 0 and var unit) _host.WaveformZoom = value / unit; }
    }

    double IMixLane.Scroll
    {
        get
        {
            var (own, other) = (Of(EditsOutgoing), Of(!EditsOutgoing));
            if (own.Duration <= 0 || other.Duration <= 0) return 0;
            return (other.Trigger + (_host.WaveformScroll * own.Duration - own.Trigger) / own.Rate * other.Rate) / other.Duration;
        }
        set
        {
            var (own, other) = (Of(EditsOutgoing), Of(!EditsOutgoing));
            if (own.Duration <= 0 || other.Duration <= 0) return;
            _host.WaveformScroll = (own.Trigger + (value * other.Duration - other.Trigger) / other.Rate * own.Rate) / own.Duration;
        }
    }

    bool IMixLane.FollowsPlayhead { get => _host.FollowPlayhead; set => _host.FollowPlayhead = value; }
    bool IMixLane.LeadsTest => TestSeconds != null;
    double? IMixLane.MeetSeconds => MeetOf(!EditsOutgoing);
    void IMixLane.MeetAt(double seconds) => MeetAt(!EditsOutgoing, seconds);
    void IMixLane.StartAt(double seconds) => StartAt(!EditsOutgoing, seconds);

    /// <summary>The lanes show what the closed overlay shows.</summary>
    public void ShowWholeMix()
    {
        if (_editor?.Overlay is not { } mix || !HasPair) return;
        var own = Of(EditsOutgoing);
        if (own.Duration <= 0) return;
        _host.WaveformZoom = own.Duration / (mix.SpanSeconds * own.Rate);
        _host.WaveformScroll = (own.Trigger + mix.StartTime * own.Rate) / own.Duration;
    }

    // ── Playheads and keys ────────────────────────────────────────────────

    /// <summary>Where the mix test is in the open track; null when it isn't playing there.</summary>
    public double? TestSeconds => Editor is not { IsPlaying: true } editor ? null
        : (EditsOutgoing ? editor.PreviewPlayheadOutgoingSeconds : editor.PreviewPlayheadIncomingSeconds) is { } at && at >= 0 && at <= _host.TrackDuration ? at : null;

    public bool IsTesting => Editor is { IsPlaying: true };

    private bool _partnerActive;
    /// <summary>The other track was touched last: the keys act on it.</summary>
    public bool IsPartnerActive
    {
        get => _partnerActive && IsLinked && IsOpen;
        set
        {
            _partnerActive = value;
            if (HasPair) _editor!.ActivateDeck(value ? Partner! : Mirror!);
            this.RaisePropertyChanged();
        }
    }

    // ── Following everything ──────────────────────────────────────────────

    private void OnTransitionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsEnabled && e.PropertyName is nameof(CueForgeTransitionsViewModel.PairTitle) or nameof(CueForgeTransitionsViewModel.Inspector)) OnPair();
    }

    private void OnItemsChanged() => _ = SyncAsync();

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsEnabled) return;
        switch (e.PropertyName)
        {
            case nameof(CueForgeViewModel.TrackHash): _ = SyncAsync(newTrack: true); break;
            case nameof(CueForgeViewModel.WaveformZoom) or nameof(CueForgeViewModel.WaveformScroll): Partner?.RaiseView(); break;
            case nameof(CueForgeViewModel.TrackDuration): Partner?.RaiseView(); if (HasPair && IsClosed) ShowWholeMix(); break;
            case nameof(CueForgeViewModel.GridBpm) or nameof(CueForgeViewModel.GridOffset): PushGrid(); break;
            case nameof(CueForgeViewModel.CurrentPlayPosition): PushPlayhead(); break;
            case nameof(CueForgeViewModel.IsPlaying) when _host.IsPlaying:
                Partner?.Stop();
                if (IsTesting) _editor!.PauseCommand.Execute().Subscribe();
                break;
        }
    }

    private void OnHostSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!HasPair) return;
        if (e.PropertyName == nameof(CueEditorSession.CueRevision)) { PushCues(); FollowUndoneMove(); RaiseMeeting(); }
        else if (e.PropertyName == nameof(CueEditorSession.IsDirty)) RaiseState();
    }

    private void OnHostCueMoved(object? sender, (double From, double To) move)
    {
        if (HasPair) FollowCue(EditsOutgoing, move.From, move.To);
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MixTransitionViewModel.HasLoadedPair): AttachPair(); RaiseAll(); break;
            case nameof(MixTransitionViewModel.Overlay):
                if (HasPair) { Measure(); FollowUndoneMove(); Partner!.RaiseView(); if (IsClosed) ShowWholeMix(); }
                break;
            case nameof(MixTransitionViewModel.SaveStateText): RaiseState(); break;
            case nameof(MixTransitionViewModel.IsCueEditMode): this.RaisePropertyChanged(nameof(ShowsCueDetails)); break;
            case nameof(MixTransitionViewModel.IsPlaying) or nameof(MixTransitionViewModel.OverlayPlayheadSeconds):
                this.RaisePropertyChanged(nameof(IsTesting));
                this.RaisePropertyChanged(nameof(TestSeconds));
                break;
        }
    }

    private void RaiseMeeting()
    {
        foreach (var name in new[] { nameof(MeetingText), nameof(MeetSeconds), nameof(TrackMeetSeconds), nameof(TrackMixStart), nameof(TrackMixEnd), nameof(TrackMixLoop), nameof(ArrangesTrack) })
            this.RaisePropertyChanged(name);
        Partner?.RaiseView();
        RaiseState();
    }

    private void RaiseState()
    {
        this.RaisePropertyChanged(nameof(HasUnsavedChanges));
        this.RaisePropertyChanged(nameof(OffersEdit));
        this.RaisePropertyChanged(nameof(StateText));
    }

    private void RaiseOpen()
    {
        foreach (var name in new[] { nameof(IsOpen), nameof(IsClosed), nameof(Fold), nameof(ShowsTrackTools), nameof(IsPartnerActive), nameof(OffersClose), nameof(ShowsOverlap), nameof(ShowsBoth) })
            this.RaisePropertyChanged(name);
        RaiseState();
    }

    private void RaiseSides()
    {
        foreach (var name in new[] { nameof(HasBefore), nameof(HasAfter), nameof(BeforeTitle), nameof(AfterTitle), nameof(IsBefore), nameof(IsAfter), nameof(EmptyText),
                     nameof(IsLinked), nameof(ShowsOneTrack), nameof(ShowsBoard), nameof(ShowsTabs), nameof(OutgoingTitle), nameof(IncomingTitle),
                     nameof(ShowsOutgoingOnly), nameof(ShowsIncomingOnly) })
            this.RaisePropertyChanged(name);
    }

    private void RaiseAll()
    {
        foreach (var name in new[] { nameof(Editor), nameof(HasPair), nameof(HasNoPair), nameof(Partner) }) this.RaisePropertyChanged(name);
        RaiseSides();
        RaiseOpen();
        RaiseMeeting();
    }

    public void Dispose()
    {
        _transitions.PropertyChanged -= OnTransitionsChanged;
        _transitions.ItemsChanged -= OnItemsChanged;
        _host.PropertyChanged -= OnHostChanged;
        _host.Session.PropertyChanged -= OnHostSessionChanged;
        _host.Session.CueMoved -= OnHostCueMoved;
        Detach();
        _disposables.Dispose();
    }
}
