namespace UltraNote.Core;

/// <summary>What a save did.</summary>
public abstract record SaveOutcome;

/// <summary>Written (and renamed when the title changed). The note's id may have changed.</summary>
public sealed record NoteSaved(Note Note) : SaveOutcome;

/// <summary>The file changed on disk since it was opened: it was left alone and the edits went to <paramref name="Copy"/>.</summary>
public sealed record NoteConflict(Note Original, Note Copy) : SaveOutcome;

/// <summary>What is on disk for an open note, compared with what the store last read or wrote.</summary>
public abstract record DiskState;

/// <summary>Same bytes, or a file another program is holding right now: a save checks again.</summary>
public sealed record DiskUnchanged : DiskState;

public sealed record DiskChanged(Note Note) : DiskState;

public sealed record DiskMissing : DiskState;
