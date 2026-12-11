using System;
using System.Collections.Generic;
using System.Linq;

namespace Nyangjari.Core
{
    /// <summary>
    /// One puzzle as stored in a pack JSON (plan §1 format). Cells are row-major (<c>r * size + c</c>).
    /// <c>regions</c> is one letter per cell, 'A' upward in first-occurrence order.
    /// </summary>
    [Serializable]
    public sealed class Level
    {
        public string id;
        public int size;
        public int k = 1;
        public string regions;
        public int[] solution;
        public int score;
        public int tier;
        public string tech;

        Grid grid; // private: JsonUtility skips it
        public Grid Grid => grid ??= new Grid(size, k, regions.Select(ch => ch - 'A').ToArray());
    }

    [Serializable]
    public sealed class LevelPack
    {
        public List<Level> levels = new List<Level>();
    }

    /// <summary>Board geometry and per-cell helpers. Units: rows <c>0..N-1</c>, columns <c>N..2N-1</c>, regions <c>2N..</c>.</summary>
    public sealed class Grid
    {
        public readonly int N, K;
        public readonly int[] Region;
        public readonly int[][] Units;

        public Grid(int n, int k, int[] region)
        {
            N = n;
            K = k;
            Region = region;
            var units = Enumerable.Range(0, 2 * n + region.Max() + 1).Select(_ => new List<int>()).ToArray();
            for (var c = 0; c < n * n; c++)
                foreach (var u in UnitsOf(c)) units[u].Add(c);
            Units = units.Select(u => u.ToArray()).ToArray();
        }

        public int Cells => N * N;
        public int Row(int cell) => cell / N;
        public int Col(int cell) => cell % N;

        /// <summary>The row, column and region unit of a cell.</summary>
        public IEnumerable<int> UnitsOf(int cell)
        {
            yield return Row(cell);
            yield return N + Col(cell);
            yield return 2 * N + Region[cell];
        }

        /// <summary>8-direction adjacency.</summary>
        public bool Touching(int a, int b) => a != b && Math.Abs(Row(a) - Row(b)) <= 1 && Math.Abs(Col(a) - Col(b)) <= 1;

        public IEnumerable<int> Neighbours(int cell)
        {
            int r = Row(cell), c = Col(cell);
            for (var dr = -1; dr <= 1; dr++)
            for (var dc = -1; dc <= 1; dc++)
                if ((dr != 0 || dc != 0) && r + dr >= 0 && r + dr < N && c + dc >= 0 && c + dc < N)
                    yield return (r + dr) * N + c + dc;
        }
    }

    /// <summary>The three rules, in rule-card order.</summary>
    public enum Rule { None = -1, Line, Region, Touch }

    public static class Rules
    {
        /// <summary>
        /// Which rule a cat on <paramref name="cell"/> breaks against the cats already on the board, and the cats it clashes with:
        /// its row or column (Line) or region already holding K cats, else touching cats. None = no rule broken, the cell is just not in the solution.
        /// </summary>
        public static (Rule rule, int[] cats) Conflict(Grid g, IReadOnlyList<Mark> marks, int cell)
        {
            foreach (var u in g.UnitsOf(cell))
            {
                var cats = g.Units[u].Where(c => c != cell && marks[c] == Mark.Cat).ToArray();
                if (cats.Length >= g.K) return (u < 2 * g.N ? Rule.Line : Rule.Region, cats);
            }
            var touching = g.Neighbours(cell).Where(c => marks[c] == Mark.Cat).ToArray();
            return (touching.Length > 0 ? Rule.Touch : Rule.None, touching);
        }

        /// <summary>Exactly K cats in every row, column and region, and no two cats touching in any of 8 directions.</summary>
        public static bool IsValidSolution(Grid g, IReadOnlyCollection<int> cats)
        {
            if (cats.Any(c => c < 0 || c >= g.Cells) || cats.Distinct().Count() != cats.Count) return false;
            var count = new int[g.Units.Length];
            foreach (var c in cats)
                foreach (var u in g.UnitsOf(c)) count[u]++;
            return count.All(n => n == g.K) && !cats.Any(a => cats.Any(b => g.Touching(a, b)));
        }
    }
}
