using System;
using System.Collections.Generic;
using System.Linq;

namespace Nyangjari.Core
{
    public enum Mark : byte { Empty, X, Cat, WrongX }

    public enum BoardStatus { Playing, Solved, Failed }

    /// <summary>What one Board call changed, so the view can redraw cells and pick sfx/haptics.</summary>
    public sealed class MoveResult
    {
        public readonly List<int> Changed = new List<int>();
        /// <summary>Units (Grid numbering) this move completed: K cats and no Empty cell left.</summary>
        public readonly List<int> Completed = new List<int>();
        public bool HeartLost, Solved, Failed;
    }

    /// <summary>
    /// Play state of one level. Rules (spec AC-C2..C4, plan §9 G14/G15):
    /// Tap toggles X on Empty/X; on a Cat or red X a single tap does nothing (a cat is removed by double tap).
    /// DoubleTap first reverts the X the preceding Tap put on that same cell (leaving no undo entry), then toggles the cat.
    /// A cat on a non-solution cell becomes a persistent red <see cref="Mark.WrongX"/> and costs a heart.
    /// Undo pops X batches only (tap, drag, auto-X, hint-X via <see cref="DragX"/>); cats and mistakes are never undone.
    /// </summary>
    public sealed class Board
    {
        sealed class Batch
        {
            public readonly List<int> Cells = new List<int>();
            public Mark From, To;
        }

        readonly Mark[] marks;
        readonly Stack<Batch> undo = new Stack<Batch>();
        Batch lastTap; // the batch the latest Tap pushed; a DoubleTap on that cell reverts it

        public Board(Level level, int maxHearts = 3)
        {
            Level = level;
            Grid = level.Grid;
            MaxHearts = maxHearts;
            marks = new Mark[Grid.Cells];
            Restart();
        }

        public Level Level { get; }
        public Grid Grid { get; }
        public IReadOnlyList<Mark> Marks => marks;
        public int MaxHearts { get; }
        public int Hearts { get; private set; }
        public int Mistakes { get; private set; }
        public BoardStatus Status { get; private set; }
        /// <summary>Option: after a correct cat, X its 8 neighbours plus every row/column/region of it that now holds K cats.</summary>
        public bool AutoX { get; set; }
        public int UndoCount => undo.Count;

        public MoveResult Tap(int cell)
        {
            var r = new MoveResult();
            lastTap = null;
            if (Status == BoardStatus.Playing && marks[cell] <= Mark.X)
                lastTap = Apply(r, new[] { cell }, marks[cell], marks[cell] == Mark.X ? Mark.Empty : Mark.X);
            return Done(r);
        }

        public MoveResult DoubleTap(int cell)
        {
            var r = new MoveResult();
            if (Status != BoardStatus.Playing) return r;
            if (lastTap != null && undo.Count > 0 && undo.Peek() == lastTap && lastTap.Cells[0] == cell)
                Revert(undo.Pop(), r);
            lastTap = null;

            if (marks[cell] == Mark.WrongX) return r;
            if (!r.Changed.Contains(cell)) r.Changed.Add(cell);
            if (marks[cell] == Mark.Cat)
            {
                marks[cell] = Mark.Empty;
            }
            else if (Array.IndexOf(Level.solution, cell) >= 0)
            {
                marks[cell] = Mark.Cat;
                if (AutoX)
                    Apply(r, Grid.Neighbours(cell).Concat(Grid.UnitsOf(cell)
                        .Where(u => Grid.Units[u].Count(c => marks[c] == Mark.Cat) >= Grid.K)
                        .SelectMany(u => Grid.Units[u])).ToList(), Mark.Empty, Mark.X);
                Done(r); // only a correct cat completes units here: a wrong one refilling a unit its own first tap opened is no win
                if (Level.solution.All(c => marks[c] == Mark.Cat))
                    Status = BoardStatus.Solved;
                r.Solved = Status == BoardStatus.Solved;
            }
            else
            {
                marks[cell] = Mark.WrongX;
                Mistakes++;
                Hearts--;
                r.HeartLost = true;
                if (Hearts <= 0) Status = BoardStatus.Failed;
                r.Failed = Status == BoardStatus.Failed;
            }
            return r;
        }

        /// <summary>Marks the Empty cells among <paramref name="cells"/> as X in one undo batch (drag commit, hint X).</summary>
        public MoveResult DragX(IEnumerable<int> cells)
        {
            var r = new MoveResult();
            lastTap = null;
            if (Status == BoardStatus.Playing) Apply(r, cells, Mark.Empty, Mark.X);
            return Done(r);
        }

        public MoveResult Undo()
        {
            var r = new MoveResult();
            lastTap = null;
            if (Status == BoardStatus.Playing && undo.Count > 0) Revert(undo.Pop(), r);
            return r;
        }

        /// <summary>Continue after failing (reward revive or coin continue): one heart, marks kept.</summary>
        public void Revive()
        {
            if (Status != BoardStatus.Failed) return;
            Hearts = 1;
            Status = BoardStatus.Playing;
        }

        public void Restart()
        {
            Array.Clear(marks, 0, marks.Length);
            undo.Clear();
            lastTap = null;
            Hearts = MaxHearts;
            Mistakes = 0;
            Status = BoardStatus.Playing;
        }

        bool IsComplete(int unit) =>
            Grid.Units[unit].Count(c => marks[c] == Mark.Cat) == Grid.K && Grid.Units[unit].All(c => marks[c] != Mark.Empty);

        // A unit can only turn complete through one of its own cells, so the changed cells' units are the candidates.
        MoveResult Done(MoveResult r)
        {
            r.Completed.AddRange(r.Changed.SelectMany(Grid.UnitsOf).Distinct().Where(IsComplete));
            return r;
        }

        Batch Apply(MoveResult r, IEnumerable<int> cells, Mark from, Mark to)
        {
            var b = new Batch { From = from, To = to };
            foreach (var c in cells)
                if (marks[c] == from)
                {
                    marks[c] = to;
                    b.Cells.Add(c);
                    r.Changed.Add(c);
                }
            if (b.Cells.Count == 0) return null;
            undo.Push(b);
            return b;
        }

        // Only cells still showing the batch's mark go back, so undoing an old X batch never removes a cat placed since.
        void Revert(Batch b, MoveResult r)
        {
            foreach (var c in b.Cells)
                if (marks[c] == b.To)
                {
                    marks[c] = b.From;
                    r.Changed.Add(c);
                }
        }
    }
}
