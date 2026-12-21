namespace WidgetCore;

public sealed class PicturePuzzle
{
    private readonly int[] tiles = new int[16];
    public int this[int position] => tiles[position];
    public int Gap { get; private set; }
    public int Moves { get; private set; }
    public bool Solved => tiles.Index().All(t => t.Index == t.Item);

    public PicturePuzzle() => Reset();

    public void Reset()
    {
        for (int i = 0; i < tiles.Length; i++) tiles[i] = i;
        Gap = 15;
        // Work backwards from a complete picture so the opening layout is solvable.
        foreach (int position in new[] { 14, 10, 11, 7, 6, 10, 14, 15, 11 }) Slide(position);
        Moves = 0;
    }

    public bool CanMove(int position) => position is >= 0 and < 16 && !Solved &&
        Math.Abs(position % 4 - Gap % 4) + Math.Abs(position / 4 - Gap / 4) == 1;

    public bool Move(int position)
    {
        if (!CanMove(position)) return false;
        Slide(position);
        Moves++;
        return true;
    }

    private void Slide(int position)
    {
        (tiles[Gap], tiles[position]) = (tiles[position], tiles[Gap]);
        Gap = position;
    }
}
