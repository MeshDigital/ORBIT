using System;

namespace SLSKDONET.Services.Export;

/// <summary>How a Rekordbox XML gets into Rekordbox. One text, so every export says the same.</summary>
public static class RekordboxImportHelp
{
    /// <summary>For a notification.</summary>
    public const string Short =
        "In Rekordbox: pick this file under Preferences → Advanced → rekordbox xml, then right-click the playlist in the rekordbox xml tree → Import Playlist.";

    /// <summary>
    /// The full steps. Rekordbox doesn't refresh the cues of tracks it already has when a playlist is
    /// imported; importing the tracks themselves does.
    /// </summary>
    public static string Steps(string xmlPath) => string.Join(Environment.NewLine,
        "1. Preferences → View: turn on \"rekordbox xml\" in the tree.",
        "2. Preferences → Advanced → rekordbox xml: choose this file:",
        $"    {xmlPath}",
        "3. In the tree, open rekordbox xml and press its reload button.",
        "4. Right-click the playlist → Import Playlist.",
        "5. For tracks Rekordbox already had: open the playlist under rekordbox xml, select all tracks, right-click → Import To Collection. Without this step they keep their old cues and beat grid.");
}
