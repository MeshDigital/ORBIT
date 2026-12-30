using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using SLSKDONET.Models;
using SLSKDONET.Services.AudioAnalysis;
using SLSKDONET.Services.Export;
using SLSKDONET.Services.Rekordbox;
using SLSKDONET.Utils;
using SLSKDONET.Views;

namespace SLSKDONET.ViewModels;

public sealed record RekordboxGridOption(RekordboxGridChoice Choice, string Text)
{
    public override string ToString() => Text;
}

/// <summary>One track in the "Send to Rekordbox" window.</summary>
public sealed class RekordboxSendRow : INotifyPropertyChanged
{
    private readonly Action _changed;
    private readonly Func<bool> _replacesOwn;
    private RekordboxGridOption? _choice;

    internal RekordboxSendRow(RekordboxSendItem item, Action changed, Func<bool> replacesOwn)
    {
        (Item, _changed, _replacesOwn) = (item, changed, replacesOwn);
        if (item.Verdict == GridVerdict.Same) return;
        var options = new List<RekordboxGridOption> { new(RekordboxGridChoice.LeaveAlone, "Change nothing") };
        // A grid the user made in ORBIT is never replaced; a track without a grid in ORBIT has none to send.
        if (!item.GridIsUsers) options.Insert(0, new(RekordboxGridChoice.Rekordbox, "Use Rekordbox's grid"));
        if (item.OurCues.Count > 0 || item.GridIsUsers || item.Verdict != GridVerdict.Rekordbox) options.Insert(0, new(RekordboxGridChoice.Orbit, "Use ORBIT's grid"));
        Options = options;
        _choice = options.FirstOrDefault(o => o.Choice == item.Grid);
    }

    public RekordboxSendItem Item { get; }
    public string Title => Item.Label;
    public IReadOnlyList<RekordboxGridOption> Options { get; } = Array.Empty<RekordboxGridOption>();
    internal bool ChangedByUser { get; private set; }
    public bool HasChoice => Options.Count > 0;

    public RekordboxGridOption? Choice
    {
        get => _choice;
        set
        {
            if (value is null || value == _choice) return;
            _choice = value;
            ChangedByUser = true;
            Item.Grid = value.Choice;
            Refresh();
            _changed();
        }
    }

    /// <summary>What will happen to this track, in words.</summary>
    public string What
    {
        get
        {
            string cues = CountFormat.Of(Item.OurCues.Count, "cue");
            if (Item.IsNew) return Item.OurCues.Count > 0 ? $"New in Rekordbox, with {cues}" : "New in Rekordbox, without cues";
            if (Item.Grid == RekordboxGridChoice.LeaveAlone)
                return Item.Verdict == GridVerdict.Unclear ? "Stays as it is. The music doesn't say whose beat grid is right: check it by ear" : "Stays as it is";
            bool keepsOwn = Item.CuesDiffer && Item.TheirCuesAreOwn && !_replacesOwn();
            string change = keepsOwn ? "its cues in Rekordbox stay" : Item.CuesDiffer ? Item.TheirCues.Count > 0 ? $"{cues}, replacing {Item.TheirCues.Count}" : cues : "same cues";
            return Item.Grid switch
            {
                RekordboxGridChoice.Orbit => $"{(Item.GridIsUsers ? "The beat grid you set in ORBIT" : "ORBIT's beat grid")}, {change}",
                RekordboxGridChoice.Rekordbox => keepsOwn ? $"ORBIT takes over Rekordbox's beat grid; {change}" : "ORBIT takes over Rekordbox's beat grid and places its automatic cues again",
                _ => Item.CuesDiffer ? char.ToUpperInvariant(change[0]) + change[1..] : "Already the same",
            };
        }
    }

    internal int Order => Item.Verdict == GridVerdict.Unclear ? 0 : HasChoice ? 1 : Item.IsNew ? 2 : Item.CuesDiffer ? 3 : 4;

    internal void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(What)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Choice)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>The "Send to Rekordbox" window: compares, shows what will change, sends, and says what is left to do.</summary>
public sealed class RekordboxSendViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly RekordboxSendService _service;
    private readonly ILogger _logger;
    private readonly string? _playlistName;
    private readonly IReadOnlyList<PlaylistTrack> _tracks;
    private readonly CancellationTokenSource _cts = new();
    private RekordboxSendPlan? _plan;
    private bool _isBusy = true, _isDone, _replaceOwnCues, _removeOthers;
    private string _status = "Reading Rekordbox's library…", _problem = "", _result = "", _steps = "";
    private double _progress;

    /// <param name="playlistName">Null sends the tracks without a playlist.</param>
    public RekordboxSendViewModel(RekordboxSendService service, string? playlistName, IReadOnlyList<PlaylistTrack> tracks, ILogger logger)
    {
        (_service, _playlistName, _tracks, _logger) = (service, playlistName, tracks, logger);
        SendCommand = new AsyncRelayCommand(SendAsync, () => CanSend);
    }

    public string Heading => _playlistName != null ? $"Send \"{_playlistName}\" to Rekordbox"
        : _tracks.Count == 1 ? $"Send \"{_tracks[0].Title}\" to Rekordbox" : $"Send {CountFormat.Of(_tracks.Count, "track")} to Rekordbox";

    public ObservableCollection<RekordboxSendRow> Rows { get; } = new();
    public ICommand SendCommand { get; }

    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) Refresh(); } }
    public bool IsDone { get => _isDone; private set { if (Set(ref _isDone, value)) Refresh(); } }
    public bool IsChoosing => !IsBusy && !IsDone && _plan != null;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public double Progress { get => _progress; private set { if (Set(ref _progress, value)) Raise(nameof(HasProgress)); } }
    public bool HasProgress => _progress > 0;
    /// <summary>Why it can't be sent now; empty when it can.</summary>
    public string Problem { get => _problem; private set { if (Set(ref _problem, value)) Raise(nameof(HasProblem)); } }
    public bool HasProblem => _problem.Length > 0;
    public string Result { get => _result; private set => Set(ref _result, value); }
    /// <summary>What to do in Rekordbox; empty when nothing is left.</summary>
    public string Steps { get => _steps; private set { if (Set(ref _steps, value)) Raise(nameof(HasSteps)); } }
    public bool HasSteps => _steps.Length > 0;

    private string _rekordboxOpen = "";
    private bool _checking;
    /// <summary>Set while Rekordbox is open and ORBIT would write into its library.</summary>
    public string RekordboxOpen { get => _rekordboxOpen; private set { if (Set(ref _rekordboxOpen, value)) Refresh(); } }
    public bool IsRekordboxOpen => IsChoosing && Direct && HasWork && _rekordboxOpen.Length > 0;

    /// <summary>
    /// The window calls this every few seconds. Once Rekordbox is closed it compares again: Rekordbox saves
    /// its library when it closes, and cues may have been changed there meanwhile.
    /// </summary>
    public async Task CheckRekordboxAsync()
    {
        if (_checking || !IsChoosing || !Direct) return;
        _checking = true;
        try
        {
            var open = await Task.Run(_service.RekordboxOpenText);
            if (!IsChoosing) return;
            bool closed = RekordboxOpen.Length > 0 && open.Length == 0;
            RekordboxOpen = open;
            if (closed) await CompareAgainAsync("Rekordbox is closed. Comparing again…");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Send to Rekordbox: couldn't tell whether Rekordbox is open; sending checks it again");
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>Compares again and keeps the grids the user chose by hand.</summary>
    private async Task CompareAgainAsync(string status)
    {
        var chosen = Rows.Where(r => r.ChangedByUser).ToDictionary(r => r.Item.Track.ResolvedFilePath, r => r.Item.Grid);
        (Status, Progress, Problem) = (status, 0, "");
        IsBusy = true;
        Rows.Clear();
        _plan = null;
        await LoadAsync();
        foreach (var row in Rows)
            if (chosen.TryGetValue(row.Item.Track.ResolvedFilePath, out var grid) && row.Options.FirstOrDefault(o => o.Choice == grid) is { } option) row.Choice = option;
    }

    private bool Direct => _plan != null && _service.CanWriteDirectly(_plan);
    private bool SendsCues(RekordboxSendItem i) => !i.IsNew && i.CuesDiffer && i.Grid != RekordboxGridChoice.LeaveAlone && (!i.TheirCuesAreOwn || ReplaceOwnCues);
    private int OwnCueTracks => _plan?.Items.Count(i => i.TheirCuesAreOwn && i.CuesDiffer && i.Grid != RekordboxGridChoice.LeaveAlone) ?? 0;

    public bool HasOwnCues => IsChoosing && OwnCueTracks > 0;
    public string OwnCuesText => $"Replace the cues {CountFormat.Of(OwnCueTracks, "track")} already {(OwnCueTracks == 1 ? "has" : "have")} in Rekordbox";
    public bool ReplaceOwnCues
    {
        get => _replaceOwnCues;
        set { if (Set(ref _replaceOwnCues, value)) { foreach (var row in Rows) row.Refresh(); Refresh(); } }
    }

    public bool HasOthers => IsChoosing && Direct && _plan!.OnlyInTheirPlaylist.Count > 0;
    public string OthersText => $"Remove {CountFormat.Of(_plan?.OnlyInTheirPlaylist.Count ?? 0, "track")} from Rekordbox's playlist that {(_plan?.OnlyInTheirPlaylist.Count == 1 ? "isn't" : "aren't")} in ORBIT's";
    public string OthersTip => string.Join(Environment.NewLine, (_plan?.OnlyInTheirPlaylist ?? Array.Empty<string>()).Take(12));
    public bool RemoveOthers { get => _removeOthers; set { if (Set(ref _removeOthers, value)) Refresh(); } }

    /// <summary>The whole send in one or two sentences.</summary>
    public string Summary
    {
        get
        {
            if (_plan == null) return "";
            var parts = new List<string>();
            void Add(int n, string text) { if (n > 0) parts.Add($"{CountFormat.N(n)} {text}"); }
            Add(_plan.Items.Count(i => i.IsNew), "new");
            Add(_plan.Items.Count(SendsCues), "with new cues");
            Add(_plan.Items.Count(i => i.Grid == RekordboxGridChoice.Orbit), "with ORBIT's beat grid");
            Add(_plan.Items.Count(i => i.Grid == RekordboxGridChoice.Rekordbox), "where ORBIT takes over Rekordbox's grid");
            Add(_plan.Items.Count(i => i.Verdict == GridVerdict.Unclear && i.Grid == RekordboxGridChoice.LeaveAlone), "to check by ear");
            string list = _plan.PlaylistName == null ? "" : _plan.PlaylistIsAmbiguous
                ? " Rekordbox has several playlists with this name, so ORBIT leaves them alone."
                : !_plan.PlaylistDiffers ? " The playlist is already the same." : _plan.PlaylistExists ? " The playlist gets ORBIT's order." : " The playlist is new in Rekordbox.";
            return $"{CountFormat.Of(_plan.Items.Count, "track")}: {(parts.Count > 0 ? string.Join(", ", parts) : "nothing to change")}.{list}";
        }
    }

    public string LeftOutText => _plan is not { LeftOut.Count: > 0 } ? "" : $"{CountFormat.Of(_plan.LeftOut.Count, "entry", "entries")} can't be sent";
    public string LeftOutTip => string.Join(Environment.NewLine, (_plan?.LeftOut ?? Array.Empty<string>()).Take(20));
    public bool HasLeftOut => LeftOutText.Length > 0;

    /// <summary>How it gets there, said before the button is pressed.</summary>
    public string RouteText
    {
        get
        {
            if (_plan == null) return "";
            if (_plan.ReadProblem != null) return $"{_plan.ReadProblem} ORBIT makes a file you import in Rekordbox.";
            if (Direct)
                return "ORBIT backs up Rekordbox's library and writes straight into it; Rekordbox must be closed."
                    + (_plan.Items.Any(i => !i.IsNew && i.Grid == RekordboxGridChoice.Orbit) ? " Beat grids need one import in Rekordbox afterwards." : "")
                    + (_plan.Items.Any(i => i.IsNew) ? " Rekordbox makes the waveforms of new tracks when it analyses them." : "");
            return "ORBIT makes a file you import in Rekordbox."
                + (_service.DirectWriteIsOn ? "" : " To skip that step, turn on Settings → Advanced → Rekordbox library write.");
        }
    }

    private bool HasWork => _plan != null && (_plan.PlaylistDiffers
        || _plan.Items.Any(i => i.IsNew || i.Grid is RekordboxGridChoice.Orbit or RekordboxGridChoice.Rekordbox || SendsCues(i)));
    public bool CanSend => IsChoosing && HasWork && !IsRekordboxOpen;
    public string SendLabel => Direct ? "Back up and send" : "Make import file";
    public string CloseLabel => IsDone || (IsChoosing && !HasWork) ? "Close" : "Cancel";

    /// <summary>Compares with Rekordbox. Never throws.</summary>
    public async Task LoadAsync()
    {
        try
        {
            var progress = new Progress<(int Done, int Total)>(p =>
            {
                if (p.Total == 0 || !IsBusy) return;
                Status = $"Listening to the tracks whose beat grids differ: {p.Done} of {p.Total}";
                Progress = 100.0 * p.Done / p.Total;
            });
            var plan = await Task.Run(() => _service.PlanAsync(_playlistName, _tracks, progress, _cts.Token), _cts.Token);
            _plan = plan;
            _rekordboxOpen = Direct ? await Task.Run(_service.RekordboxOpenText) : "";
            foreach (var row in plan.Items.Select(i => new RekordboxSendRow(i, Refresh, () => ReplaceOwnCues)).OrderBy(r => r.Order)) Rows.Add(row);
        }
        catch (OperationCanceledException)
        {
            return; // intentional: the window was closed while comparing.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Send to Rekordbox: comparing failed");
            Problem = $"Couldn't compare with Rekordbox: {ex.Message}";
        }
        IsBusy = false;
        Refresh();
    }

    internal async Task SendAsync()
    {
        if (!CanSend) return;
        Problem = "";
        (Status, Progress) = ("Sending…", 0);
        IsBusy = true;
        try
        {
            var options = new RekordboxSendOptions(ReplaceOwnCues, RemoveOthers);
            var plan = _plan!;
            // Not cancellable: closing the window mustn't stop a write halfway through its checks.
            var result = await Task.Run(() => _service.SendAsync(plan, options));
            if (result.IsOutdated)
            {
                await CompareAgainAsync("Rekordbox's library changed. Comparing again…");
                Problem = "Rekordbox's library changed after ORBIT compared it, so nothing was sent. This is the new comparison: check it and send again.";
                return;
            }
            if (!result.Success) { Problem = result.Message; return; }
            Steps = StepsFor(result, plan);
            Result = result.Message.Length > 0 ? result.Message : "The import file is ready.";
            IsDone = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Send to Rekordbox failed");
            Problem = $"Sending failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string StepsFor(RekordboxSendResult result, RekordboxSendPlan plan)
    {
        string newTracks = result.WroteDirectly && plan.Items.Any(i => i.IsNew)
            ? "Open Rekordbox. If the new tracks have no waveform yet, select them, right-click → Analyze Track." : "";
        if (result.ImportFile == null) return newTracks;
        if (newTracks.Length > 0) newTracks += Environment.NewLine + Environment.NewLine + "Then, for ORBIT's beat grids:" + Environment.NewLine;
        if (result.WroteDirectly || result.ImportList != plan.PlaylistName) return newTracks + RekordboxImportHelp.TrackSteps(result.ImportFile!, result.ImportList!);
        return RekordboxImportHelp.Steps(result.ImportFile!);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private void Refresh()
    {
        foreach (var name in new[] { nameof(IsChoosing), nameof(IsRekordboxOpen), nameof(RekordboxOpen), nameof(HasOwnCues), nameof(OwnCuesText), nameof(HasOthers), nameof(OthersText), nameof(OthersTip), nameof(Summary),
                     nameof(LeftOutText), nameof(LeftOutTip), nameof(HasLeftOut), nameof(RouteText), nameof(CanSend), nameof(SendLabel), nameof(CloseLabel) }) Raise(name);
        (SendCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    public event PropertyChangedEventHandler? PropertyChanged;
}
