namespace FutureCop.Assets;

/// <summary>Initial main-menu descriptor from the unmodified retail front end.</summary>
public sealed class MainMenu
{
    public sealed record Entry(string Text, int Y, bool Enabled);
    private static readonly Entry[] MenuEntries = {
        new("SINGLE PLAYER", 72, true),
        new("2 PLAYER COOPERATIVE", 83, true),
        new("CASE REVIEWS", 94, false),
        new("SINGLE PLAYER", 124, true),
        new("2 PLAYER COMPETITIVE", 135, true),
        new("VICTORY PARADES", 146, false),
        new("LOAD GAME", 176, true),
    };
    private readonly Entry[] _entries = (Entry[])MenuEntries.Clone();
    public IReadOnlyList<Entry> Entries => _entries;
    internal void Enable(int index) => _entries[index] = _entries[index] with { Enabled = true };
    public int SelectedIndex { get; private set; }

    public void Move(int direction)
    {
        if (direction == 0) return;
        int step = Math.Sign(direction);
        var navigation = _entries.Select(e => new MenuNavigation.Item(e.Enabled, 0)).ToArray();
        SelectedIndex = MenuNavigation.Select(navigation, SelectedIndex + step, step, 0, SelectedIndex);
    }
}
