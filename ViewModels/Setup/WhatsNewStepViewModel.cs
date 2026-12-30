using System.Collections.Generic;

namespace SLSKDONET.ViewModels.Setup;

/// <summary>One highlight on the "What's new" page.</summary>
public sealed record WhatsNewItem(string Title, string Detail);

/// <summary>
/// Landing page for the upgrade re-onboarding: a short summary of what changed since the
/// first-run wizard. Informational only (like Welcome) — it writes nothing.
/// </summary>
public sealed class WhatsNewStepViewModel : SetupStepViewModel
{
    public override string Title => "What's new in ORBIT";
    public override string ShortTitle => "What's new";
    public override string Subtitle => "Here's what changed since you last set ORBIT up. Your settings are already in place; this page just points out what's new.";
    public override bool AppearsInSummary => false;

    public IReadOnlyList<WhatsNewItem> Items { get; } = new[]
    {
        new WhatsNewItem("A new Cue Forge", "Open Cue Forge and press V2 at the top right. A track and the mix into the next one now share a page: set a cue and hear straight away whether the two fit. The mix is one waveform that splits in two when you edit. Press V2 again for the page you know."),
        new WhatsNewItem("Every track checked once", "Good, next track in the new Cue Forge marks a track as checked and opens the next one that still needs a look. The page shows how many are left."),
        new WhatsNewItem("Send to Rekordbox", "Right-click a track or playlist, or use the button in Cue Forge. ORBIT compares with your Rekordbox library, shows what will change, and sends cues, playlist and beat grids. Where the beat grids differ it listens to the music. Cues you set in Rekordbox stay unless you say otherwise."),
        new WhatsNewItem("Straight into Rekordbox, if you want", "Normally you import one file in Rekordbox. Turn on Settings → Advanced → Rekordbox library write and ORBIT adds new tracks (on Windows), cues and playlists itself, after a backup. Rekordbox must be closed; ORBIT checks and waits."),
        new WhatsNewItem("Loops that play in the mix", "Loop the outgoing track before or during a mix, for as many bars as you choose. The waveform shows where the loop starts, repeats and stops."),
        new WhatsNewItem("Sync", "The Sync button in the player keeps the next tracks at the tempo that is playing and starts mixes where the beats meet. It is off until you press it."),
        new WhatsNewItem("A smoother order", "If the tempos in your list jump around, ORBIT offers a better order when you press Mix. Your saved playlist stays as it is. Afterwards each track glides back to its own tempo. Settings → Playback has the choice."),
        new WhatsNewItem("Better beats, drops and genres", "Beat grids that were half a beat off are corrected, both drops land on the bass swap, and genres are worked out better."),
        new WhatsNewItem("One waveform, always moving", "Every player view shows one waveform, and the play line keeps moving wherever you look. Listening in Cue Forge pauses the player and has its own line."),
    };
}
