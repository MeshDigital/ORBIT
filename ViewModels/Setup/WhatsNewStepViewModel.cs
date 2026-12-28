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
        new WhatsNewItem("A new look, nothing lost", "The menu went from 13 entries to 8, and related pages share tabs: Get music holds Search, Import, Downloads and Intake; Backup is under Settings. Home starts with music to play. In Settings → Appearance you choose a dark or light theme, see-through glass and less motion."),
        new WhatsNewItem("One search for everything", "Press Ctrl+K or click the box at the top: open a page, run an action, find a track in your library, or search Soulseek. The one dot beside it says how Soulseek, Spotify and sharing are doing; click it for all three."),
        new WhatsNewItem("One player bar", "All player controls sit in one bar at the bottom. It opens up shortly before a mix and shows the two tracks sliding over each other; hold the mouse on them to see them apart. The queue button shows what is next on top of any page. Prefer the old bars? Turn off Settings → Appearance → Player deck."),
        new WhatsNewItem("Full-screen player with lyrics", "The full-screen player now has big lyrics that follow the song (press L), a waveform to click in, and the mix as it happens. On other pages, the microphone button shows the line being sung just above the player bar."),
        new WhatsNewItem("Mini player", "Ctrl+M swaps ORBIT for a small player, down to a single line. Press it again to come back."),
        new WhatsNewItem("Smoother mixes", "A mix now plays at one tempo, the bass changes hands only while both tracks are at full level, and the playing track no longer drops in volume when the next one comes in. With double drops allowed, the outgoing vocal gets to finish. You can change transitions in Cue Forge, right between the tracks."),
        new WhatsNewItem("Downloads that wait their turn", "ORBIT now stays in a busy person's queue, shows your place, and lets other downloads go ahead meanwhile. It keeps spare sources, and searches again later by itself. A failed search tells you why. Strict profiles no longer switch to MP3 by themselves: use Get the MP3 on a track."),
        new WhatsNewItem("Sharing you control", "Turning sharing off now really stops uploads. When it is on, people take turns, and you can limit slots, files per person and speed, block people, or ask for a word in chat first. Users → Uploads shows who got what."),
        new WhatsNewItem("Can others reach you?", "Settings → Connection now says whether people on Soulseek can connect to you. If they can't, ORBIT can open the port on your router for as long as you're connected; that switch is off until you turn it on."),
        new WhatsNewItem("Library without the freezes", "The Library no longer freezes while tracks are analysed, and the Analysis page opens right away on big libraries. Settings → Library lets you choose what the Library opens on."),
        new WhatsNewItem("Backup and Intake you can trust", "A backup now replaces copies that got damaged, carries on where you stopped it, and no longer brings back old names or tracks you removed. Intake adds a longer or shorter version as its own track, so your cues stay with the right one."),
        new WhatsNewItem("Lists that fill themselves", "The Library sidebar now keeps your smart playlists, by tempo, energy and rating or by genre and mood. Right-click one to change or delete it. ORBIT also counts what you play, so Most played fills up from now on."),
        new WhatsNewItem("Your library in numbers", "Analysis → Statistics shows your tempos, keys, energy, genres and artists, how many tracks are ready to play, and how big your database is and when it was last backed up."),
    };
}
