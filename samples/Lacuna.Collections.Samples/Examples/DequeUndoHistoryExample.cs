namespace Lacuna.Collections.Samples;

/// <summary>A text editor's undo history that keeps only the most recent edits.</summary>
/// <remarks>
/// Undo takes the newest edit and the cap drops the oldest, so the history needs both ends: <c>AddLast</c> and
/// <c>TryRemoveLast</c> make it a stack, and <c>RemoveFirst</c> forgets the oldest edit in O(1).
/// <see cref="Stack{T}"/> can't remove its bottom element without rebuilding the stack, and a <see cref="List{T}"/>
/// shifts every edit along when it removes the first. Redo needs only one end, so it stays a <see cref="Stack{T}"/>.
/// </remarks>
public static class DequeUndoHistoryExample
{
    private sealed record Edit(string Description, string Before, string After);

    private sealed class Editor(int maxUndo, TextWriter output)
    {
        private readonly Deque<Edit> _undo = new(maxUndo + 1);
        private readonly Stack<Edit> _redo = new();

        public string Text { get; private set; } = "";

        public void Apply(string description, string after)
        {
            _undo.AddLast(new Edit(description, Text, after));
            string note = "";
            if (_undo.Count > maxUndo)
            {
                note = $"  (forgot: {_undo.RemoveFirst().Description})";   // O(1): drop the oldest edit
            }

            if (_redo.Count > 0)
            {
                note += $"  ({_redo.Count} redo steps discarded)";
                _redo.Clear();
            }

            Text = after;
            output.WriteLine($"edit  {description,-15} -> {Text}{note}");
        }

        public void Undo()
        {
            if (!_undo.TryRemoveLast(out Edit? edit))
            {
                output.WriteLine($"undo  nothing to undo: the history keeps the last {maxUndo} edits");
                return;
            }

            _redo.Push(edit);
            Text = edit.Before;
            output.WriteLine($"undo  {edit.Description,-15} -> {Text}");
        }

        public void Redo()
        {
            if (!_redo.TryPop(out Edit? edit))
            {
                output.WriteLine("redo  nothing to redo");
                return;
            }

            _undo.AddLast(edit);
            Text = edit.After;
            output.WriteLine($"redo  {edit.Description,-15} -> {Text}");
        }
    }

    public static void Run(TextWriter output)
    {
        var editor = new Editor(maxUndo: 3, output);
        editor.Apply("type 'Hello'", "Hello");
        editor.Apply("type ' world'", "Hello world");
        editor.Apply("capitalise", "Hello World");
        editor.Apply("add '!'", "Hello World!");

        editor.Undo();
        editor.Undo();
        editor.Undo();
        editor.Undo();

        editor.Redo();
        editor.Apply("add '?'", "Hello world?");
        editor.Redo();
        output.WriteLine($"Final text: {editor.Text}");
    }
}
