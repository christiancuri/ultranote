using UltraNote.Core;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Sidebar;

/// <summary>Asks for the name of a new or renamed folder.</summary>
public sealed class FolderNameModel : DialogModel
{
    private readonly Func<string, Task> _accept;
    private string _name;

    internal FolderNameModel(StringKey title, StringKey accept, string name, Strings strings, Func<string, Task> action)
        : base(strings[title], strings[accept], strings[StringKey.Cancel])
    {
        _accept = action;
        _name = name;
        Label = strings[StringKey.Name];
    }

    public string Label { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
            {
                Raise(nameof(CanAccept));
            }
        }
    }

    public override bool CanAccept => !string.IsNullOrWhiteSpace(_name);

    public override Task AcceptAsync() => CanAccept ? _accept(_name.Trim()) : Task.CompletedTask;
}

/// <summary>Edits a note's tags as comma-separated text, with the tags already in use one click away.</summary>
public sealed class TagEditorModel : DialogModel
{
    private readonly IReadOnlyList<string> _known;
    private readonly Func<IReadOnlyList<string>, Task> _accept;
    private string _text;

    internal TagEditorModel(Note note, IReadOnlyList<string> known, Strings strings, Func<IReadOnlyList<string>, Task> accept)
        : base(strings.Format(StringKey.TagsForNote, note.Title), strings[StringKey.Done], strings[StringKey.Cancel])
    {
        _known = known;
        _accept = accept;
        _text = string.Join(", ", note.Tags);
        Label = strings[StringKey.Tags];
        Placeholder = strings[StringKey.TagsExample];
        Help = strings[StringKey.SeparateTagsWithCommas];
        SuggestionsLabel = strings[StringKey.SuggestedTags];
    }

    public string Label { get; }

    public string Placeholder { get; }

    public string Help { get; }

    public string SuggestionsLabel { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                Raise(nameof(Suggestions));
            }
        }
    }

    /// <summary>The tags in the text: trimmed, without <c>#</c>, empty ones and duplicates.</summary>
    public IReadOnlyList<string> Tags => FrontMatter.Normalize(_text.Split(','));

    /// <summary>The tags of other notes that are not in the text.</summary>
    public IReadOnlyList<string> Suggestions => [.. _known.Except(Tags, NotePath.Comparer)];

    public void Add(string tag) => Text = string.Join(", ", Tags.Append(tag));

    public override Task AcceptAsync() => _accept(Tags);
}
