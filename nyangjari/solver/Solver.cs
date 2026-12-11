using System;
using System.Collections.Generic;
using System.Linq;

namespace Nyangjari.Core
{
    public enum CellState : byte { Unknown, Cat, Empty }

    /// <summary>
    /// Candidate grid for <see cref="TechniqueSolver"/>: every cell is Unknown, Cat or Empty, with per-unit cat/unknown counts kept in step.
    /// For hints, seed it with the player's cats and only their <b>correct</b> X's, so a wrong X can never feed a deduction.
    /// </summary>
    public sealed class SolverState
    {
        public readonly Grid Grid;
        readonly CellState[] cells;
        readonly int[] catCount, unkCount; // per unit
        readonly int[][] adj;              // 8-neighbours per cell, shared with clones

        public SolverState(Grid grid, IEnumerable<int> cats = null, IEnumerable<int> empties = null)
        {
            Grid = grid;
            cells = new CellState[grid.Cells];
            catCount = new int[grid.Units.Length];
            unkCount = grid.Units.Select(u => u.Length).ToArray();
            Unknowns = grid.Cells;
            adj = Enumerable.Range(0, grid.Cells).Select(c => grid.Neighbours(c).ToArray()).ToArray();
            foreach (var c in cats ?? Enumerable.Empty<int>()) Set(c, CellState.Cat);
            foreach (var c in empties ?? Enumerable.Empty<int>()) Set(c, CellState.Empty);
        }

        SolverState(SolverState o)
        {
            Grid = o.Grid;
            adj = o.adj;
            cells = new CellState[o.cells.Length];
            catCount = new int[o.catCount.Length];
            unkCount = new int[o.unkCount.Length];
            CopyFrom(o);
        }

        public CellState this[int cell] => cells[cell];
        public int Unknowns { get; private set; }
        public int CatsIn(int unit) => catCount[unit];
        public int UnknownsIn(int unit) => unkCount[unit];
        /// <summary>Cats unit still needs: K minus the cats already in it.</summary>
        public int Need(int unit) => Grid.K - catCount[unit];
        /// <summary>First unit T2 found unsatisfiable (too few candidates, or its forced cats would touch or overfill a unit); -1 if none.</summary>
        public int BrokenUnit { get; internal set; } = -1;
        public bool Broken => BrokenUnit >= 0;
        public bool Solved => Unknowns == 0 && !Broken && catCount.All(n => n == Grid.K);
        public IEnumerable<int> Cats => Enumerable.Range(0, cells.Length).Where(c => cells[c] == CellState.Cat);
        internal int[] Adj(int cell) => adj[cell];

        public void Set(int cell, CellState v)
        {
            var old = cells[cell];
            if (old == v) return;
            cells[cell] = v;
            for (var kind = 0; kind < 3; kind++)
            {
                var u = TechniqueSolver.UnitOf(Grid, kind, cell);
                if (old == CellState.Cat) catCount[u]--;
                else if (old == CellState.Unknown) unkCount[u]--;
                if (v == CellState.Cat) catCount[u]++;
                else if (v == CellState.Unknown) unkCount[u]++;
            }
            if (old == CellState.Unknown) Unknowns--;
            if (v == CellState.Unknown) Unknowns++;
        }

        public void Apply(Step step)
        {
            foreach (var c in step.Eliminated) Set(c, CellState.Empty);
            foreach (var c in step.Placed) Set(c, CellState.Cat);
        }

        public SolverState Clone() => new SolverState(this);

        /// <summary>Overwrites this state with <paramref name="o"/> (same grid) without allocating.</summary>
        public void CopyFrom(SolverState o)
        {
            Array.Copy(o.cells, cells, cells.Length);
            Array.Copy(o.catCount, catCount, catCount.Length);
            Array.Copy(o.unkCount, unkCount, unkCount.Length);
            Unknowns = o.Unknowns;
            BrokenUnit = o.BrokenUnit;
        }
    }

    /// <summary>One deduction: technique 1..6, the cells it clears or fills, and what justifies it (for the think hint).</summary>
    public sealed class Step
    {
        public int Technique;
        public readonly List<int> Eliminated = new List<int>(), Placed = new List<int>();
        /// <summary>Cells to light up when explaining the step (the cat, unit or candidate behind it).</summary>
        public readonly List<int> Highlight = new List<int>();
        /// <summary>Grid unit indices the step reasons about. T3/T5: the confined units first, then the units they fill up.</summary>
        public readonly List<int> Units = new List<int>();
        public string ReasonKey => "think_T" + Technique;

        internal void Clear()
        {
            Eliminated.Clear();
            Placed.Clear();
            Highlight.Clear();
            Units.Clear();
        }
    }

    public sealed class SolveResult
    {
        public bool Solved;
        public readonly List<Step> Steps = new List<Step>();
        /// <summary>Steps per technique; index = technique id (0 unused).</summary>
        public readonly int[] Counts = new int[TechniqueSolver.MaxTechnique + 1];
        public int Score;
        /// <summary>e.g. "T1:4|T2:2" (techniques that fired, in id order).</summary>
        public string Tech;
        /// <summary>Final grid: the solution when solved, otherwise the point where the solver got stuck.</summary>
        public SolverState State;
    }

    /// <summary>
    /// Human techniques, tried in order T1..T6 (all k-aware; need(u) = K - cats in u):
    /// T1 Block: a cat clears its 8 neighbours and every unit of it holding K cats.
    /// T2 Single: a unit whose candidates exactly equal its need gets cats on all of them (k=2: touching ones = contradiction).
    /// T3 Confinement / T5 Pigeonhole (m=2..4): m regions whose candidates lie in rows/cols that need no more cats than they do
    ///    fill those rows/cols, so the rest of them is empty; and the same with rows/cols confined to regions.
    /// T4 Forcing: a candidate whose cat would leave some unit fewer available cells than it needs is empty.
    /// T6 Short contradiction: a candidate whose cat leads, by T1/T2 alone, to an unsatisfiable unit is empty.
    /// </summary>
    public static class TechniqueSolver
    {
        public const int MaxTechnique = 6;
        public static readonly int[] Weights = { 0, 1, 1, 3, 5, 8, 13 };

        // Unit kinds 0 rows, 1 columns, 2 regions. Pairs (A, B) for T3/T5: A units confined to B units.
        static readonly int[,] Pairs = { { 2, 0 }, { 2, 1 }, { 0, 2 }, { 1, 2 } };

        internal static int UnitOf(Grid g, int kind, int cell) =>
            kind == 0 ? cell / g.N : kind == 1 ? g.N + cell % g.N : 2 * g.N + g.Region[cell];

        /// <summary>First technique (T1 upward) that makes progress, or null when stuck or the state is broken.</summary>
        public static Step NextStep(SolverState s, bool allowT6)
        {
            var st = new Step();
            for (var t = 1; t <= (allowT6 ? 6 : 5) && !s.Broken; t++)
            {
                st.Clear();
                if (!Try(s, t, st)) continue;
                st.Technique = t;
                return st;
            }
            return null;
        }

        /// <summary>One specific technique's step, or null if it doesn't apply.</summary>
        public static Step Find(SolverState s, int technique)
        {
            var st = new Step { Technique = technique };
            return Try(s, technique, st) ? st : null;
        }

        public static SolveResult SolveLogically(Grid grid, bool allowT6)
        {
            var r = new SolveResult { State = new SolverState(grid) };
            for (Step st; (st = NextStep(r.State, allowT6)) != null;)
            {
                r.State.Apply(st);
                r.Steps.Add(st);
                r.Counts[st.Technique]++;
                r.Score += Weights[st.Technique];
            }
            r.Solved = r.State.Solved;
            r.Tech = string.Join("|", Enumerable.Range(1, MaxTechnique).Where(t => r.Counts[t] > 0).Select(t => "T" + t + ":" + r.Counts[t]));
            return r;
        }

        static bool Try(SolverState s, int t, Step st) => t switch
        {
            1 => Block(s, st),
            2 => Single(s, st),
            3 => Confine(s, st, 1, 1),
            4 => Forcing(s, st),
            5 => Confine(s, st, 2, 4),
            6 => Contradiction(s, st),
            _ => throw new ArgumentOutOfRangeException(nameof(t)),
        };

        // T1: the first cat (cell order) that still has unknown neighbours or a full unit with unknowns.
        static bool Block(SolverState s, Step st)
        {
            var g = s.Grid;
            for (var c = 0; c < g.Cells; c++)
            {
                if (s[c] != CellState.Cat) continue;
                foreach (var x in s.Adj(c))
                    if (s[x] == CellState.Unknown) st.Eliminated.Add(x);
                for (var kind = 0; kind < 3; kind++)
                {
                    var u = UnitOf(g, kind, c);
                    if (s.CatsIn(u) < g.K || s.UnknownsIn(u) == 0) continue;
                    st.Units.Add(u);
                    foreach (var x in g.Units[u])
                        if (s[x] == CellState.Unknown && !st.Eliminated.Contains(x)) st.Eliminated.Add(x);
                }
                if (st.Eliminated.Count == 0) continue;
                st.Eliminated.Sort();
                st.Highlight.Add(c);
                return true;
            }
            return false;
        }

        // T2. Also the contradiction detector: flags the state broken instead of placing.
        static bool Single(SolverState s, Step st)
        {
            var g = s.Grid;
            for (var u = 0; u < g.Units.Length; u++)
            {
                int need = s.Need(u), unk = s.UnknownsIn(u);
                if (need < 0 || unk < need) return Broke(s, st, u);
                if (need == 0 || unk > need) continue;
                foreach (var x in g.Units[u])
                    if (s[x] == CellState.Unknown) st.Placed.Add(x);
                foreach (var a in st.Placed)
                {
                    if (st.Placed.Any(b => g.Touching(a, b))) return Broke(s, st, u);
                    for (var kind = 0; kind < 3; kind++)
                    {
                        var w = UnitOf(g, kind, a);
                        if (w != u && s.CatsIn(w) + st.Placed.Count(b => UnitOf(g, kind, b) == w) > g.K) return Broke(s, st, u);
                    }
                }
                st.Units.Add(u);
                st.Highlight.AddRange(g.Units[u]);
                return true;
            }
            return false;
        }

        static bool Broke(SolverState s, Step st, int unit)
        {
            st.Clear();
            s.BrokenUnit = unit;
            return false;
        }

        // T3 (m=1) and T5 (m=2..4): smallest m first, then pair order.
        static bool Confine(SolverState s, Step st, int mMin, int mMax)
        {
            var g = s.Grid;
            for (var m = mMin; m <= mMax; m++)
            for (var p = 0; p < Pairs.GetLength(0); p++)
            {
                int ak = Pairs[p, 0], bk = Pairs[p, 1];
                var a = new List<int>();
                var masks = new List<int>(); // per A unit: bit i = its candidates touch B unit (base + i)
                foreach (var u in UnitsOfKind(g, ak))
                {
                    if (s.Need(u) <= 0 || s.UnknownsIn(u) == 0) continue;
                    var bits = 0;
                    foreach (var x in g.Units[u])
                        if (s[x] == CellState.Unknown) bits |= 1 << (UnitOf(g, bk, x) - bk * g.N);
                    a.Add(u);
                    masks.Add(bits);
                }
                if (Pick(s, st, a, masks, ak, bk, m, 0, new List<int>(), 0)) return true;
            }
            return false;
        }

        static IEnumerable<int> UnitsOfKind(Grid g, int kind) =>
            Enumerable.Range(kind * g.N, kind < 2 ? g.N : g.Units.Length - 2 * g.N);

        static bool Pick(SolverState s, Step st, List<int> a, List<int> masks, int ak, int bk, int m, int from, List<int> chosen, int bits)
        {
            if (chosen.Count == m) return Confined(s, st, chosen, ak, bk, bits);
            for (var i = from; i < a.Count; i++)
            {
                chosen.Add(a[i]);
                if (Pick(s, st, a, masks, ak, bk, m, i + 1, chosen, bits | masks[i])) return true;
                chosen.RemoveAt(chosen.Count - 1);
            }
            return false;
        }

        // The chosen A units' remaining cats all land in the B units of `bits`; if that covers the B units' need,
        // every other B cell is empty.
        static bool Confined(SolverState s, Step st, List<int> chosen, int ak, int bk, int bits)
        {
            var g = s.Grid;
            var b = new List<int>();
            for (var i = 0; i < 32; i++)
                if ((bits & 1 << i) != 0) b.Add(bk * g.N + i);
            if (chosen.Sum(u => s.Need(u)) < b.Sum(u => s.Need(u))) return false;
            foreach (var u in b)
            foreach (var x in g.Units[u])
                if (s[x] == CellState.Unknown && !chosen.Contains(UnitOf(g, ak, x))) st.Eliminated.Add(x);
            if (st.Eliminated.Count == 0) return false;
            st.Eliminated.Sort();
            st.Units.AddRange(chosen);
            st.Units.AddRange(b);
            foreach (var u in chosen) st.Highlight.AddRange(g.Units[u]);
            return true;
        }

        // T4: first candidate (cell order) whose cat would starve some unit.
        static bool Forcing(SolverState s, Step st)
        {
            var g = s.Grid;
            var own = new int[3];
            var full = new bool[3]; // c's cat would complete that unit of c
            for (var c = 0; c < g.Cells; c++)
            {
                if (s[c] != CellState.Unknown) continue;
                for (var kind = 0; kind < 3; kind++)
                {
                    own[kind] = UnitOf(g, kind, c);
                    full[kind] = s.CatsIn(own[kind]) + 1 >= g.K;
                }
                for (var v = 0; v < g.Units.Length; v++)
                {
                    var need = s.Need(v) - (Array.IndexOf(own, v) >= 0 ? 1 : 0);
                    if (need <= 0) continue;
                    var avail = 0;
                    foreach (var x in g.Units[v])
                        if (s[x] == CellState.Unknown && x != c && !g.Touching(c, x) && !InFull(g, own, full, x)) avail++;
                    if (avail >= need) continue;
                    st.Eliminated.Add(c);
                    st.Units.Add(v);
                    st.Highlight.Add(c);
                    st.Highlight.AddRange(g.Units[v].Where(x => x != c));
                    return true;
                }
            }
            return false;
        }

        static bool InFull(Grid g, int[] own, bool[] full, int x)
        {
            for (var kind = 0; kind < 3; kind++)
                if (full[kind] && UnitOf(g, kind, x) == own[kind]) return true;
            return false;
        }

        // T6: first candidate whose hypothetical cat breaks a unit under T1/T2 propagation.
        static bool Contradiction(SolverState s, Step st)
        {
            var g = s.Grid;
            var trial = s.Clone();
            var tmp = new Step();
            for (var c = 0; c < g.Cells; c++)
            {
                if (s[c] != CellState.Unknown) continue;
                trial.CopyFrom(s);
                trial.Set(c, CellState.Cat);
                while (!trial.Broken)
                {
                    tmp.Clear();
                    if (!Block(trial, tmp) && !Single(trial, tmp)) break;
                    trial.Apply(tmp);
                }
                if (!trial.Broken) continue;
                st.Eliminated.Add(c);
                st.Units.Add(trial.BrokenUnit);
                st.Highlight.Add(c);
                st.Highlight.AddRange(g.Units[trial.BrokenUnit].Where(x => x != c));
                return true;
            }
            return false;
        }
    }

    /// <summary>Brute-force solution counter (MRV backtracking over cell bitmasks).</summary>
    public static class Uniqueness
    {
        /// <summary>Number of solutions of the bare grid, stopping once <paramref name="limit"/> are found.
        /// <paramref name="solutions"/>, if given, receives each solution's cats (ascending).</summary>
        public static int Count(Grid grid, int limit = 2, List<int[]> solutions = null)
        {
            // ponytail: two-ulong masks cap the grid at 128 cells (11×11 = 121); widen the mask if boards grow.
            if (grid.Cells > 128) throw new ArgumentException("Uniqueness supports at most 128 cells", nameof(grid));
            var search = new Search(grid, limit) { Solutions = solutions };
            ulong lo = 0, hi = 0;
            for (var c = 0; c < grid.Cells; c++) SetBit(ref lo, ref hi, c);
            search.Go(lo, hi, 0, 0);
            return search.Found;
        }

        static void SetBit(ref ulong lo, ref ulong hi, int c)
        {
            if (c < 64) lo |= 1UL << c;
            else hi |= 1UL << (c - 64);
        }

        static int Pop(ulong v)
        {
            v -= (v >> 1) & 0x5555555555555555UL;
            v = (v & 0x3333333333333333UL) + ((v >> 2) & 0x3333333333333333UL);
            v = (v + (v >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
            return (int)((v * 0x0101010101010101UL) >> 56);
        }

        static int LowestBit(ulong v)
        {
            var n = 0;
            while ((v & 1) == 0) { v >>= 1; n++; }
            return n;
        }

        sealed class Search
        {
            readonly int k, limit;
            readonly ulong[] uLo, uHi, nLo, nHi; // unit masks; per-cell neighbourhood masks incl. the cell
            readonly int[][] unitsOf;
            public int Found;
            public List<int[]> Solutions;

            public Search(Grid g, int limit)
            {
                k = g.K;
                this.limit = limit;
                uLo = new ulong[g.Units.Length];
                uHi = new ulong[g.Units.Length];
                for (var u = 0; u < g.Units.Length; u++)
                    foreach (var c in g.Units[u]) SetBit(ref uLo[u], ref uHi[u], c);
                nLo = new ulong[g.Cells];
                nHi = new ulong[g.Cells];
                for (var c = 0; c < g.Cells; c++)
                    foreach (var x in g.Neighbours(c).Append(c)) SetBit(ref nLo[c], ref nHi[c], x);
                unitsOf = Enumerable.Range(0, g.Cells).Select(c => g.UnitsOf(c).ToArray()).ToArray();
            }

            // c = still-open cells, p = cats. Branch on the lowest open cell of the unit with the fewest open cells.
            public void Go(ulong cLo, ulong cHi, ulong pLo, ulong pHi)
            {
                int best = -1, bestAvail = int.MaxValue;
                for (var u = 0; u < uLo.Length; u++)
                {
                    var need = k - Pop(pLo & uLo[u]) - Pop(pHi & uHi[u]);
                    if (need == 0) continue;
                    var avail = Pop(cLo & uLo[u]) + Pop(cHi & uHi[u]);
                    if (avail < need) return;
                    if (avail < bestAvail) { best = u; bestAvail = avail; }
                }
                if (best < 0)
                {
                    Found++;
                    Solutions?.Add(Enumerable.Range(0, 128).Where(c => ((c < 64 ? pLo >> c : pHi >> (c - 64)) & 1) != 0).ToArray());
                    return;
                }

                ulong mLo = cLo & uLo[best], mHi = cHi & uHi[best];
                var x = mLo != 0 ? LowestBit(mLo) : 64 + LowestBit(mHi);
                ulong qLo = pLo, qHi = pHi, xLo = 0, xHi = 0;
                SetBit(ref qLo, ref qHi, x);
                SetBit(ref xLo, ref xHi, x);

                ulong dLo = cLo & ~nLo[x], dHi = cHi & ~nHi[x];
                foreach (var w in unitsOf[x])
                    if (Pop(qLo & uLo[w]) + Pop(qHi & uHi[w]) == k) { dLo &= ~uLo[w]; dHi &= ~uHi[w]; }
                Go(dLo, dHi, qLo, qHi);
                if (Found < limit) Go(cLo & ~xLo, cHi & ~xHi, pLo, pHi);
            }
        }
    }
}
