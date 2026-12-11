using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Nyangjari.Core
{
    public sealed class GenOptions
    {
        /// <summary>T6 policy (plan §1c): main ≥ 151 and two-cat only.</summary>
        public bool allowT6;
        /// <summary>Repair rounds before the attempt gives up (plan R2 ladder: 30, step 1 = 100).</summary>
        public int repairIters = 30;
    }

    /// <summary>
    /// Seeded level generator, k = 1 or 2. One <see cref="TryGenerate"/> call is one attempt:
    /// random solution → regions grown from the solution cats (K per region by construction) → boundary repair until
    /// <see cref="Uniqueness"/> finds one solution → <see cref="TechniqueSolver.SolveLogically"/> must solve it (score, tech).
    /// Deterministic per seed: own RNG, count budgets only. Thread-safe (no shared state).
    /// </summary>
    public static class Generator
    {
        const int CountLimit = 200; // solutions counted per repair probe: the hill-climb's gradient
        const int Probes = 6;       // cells tried per repair round

        /// <summary>FNV-1a 64 over UTF-8 <paramref name="pack"/>, a 0 byte, then the ints as little-endian int32.</summary>
        public static ulong Seed(string pack, int size, int k, int index, int attempt)
        {
            var h = 14695981039346656037UL;
            void Mix(int b)
            {
                h ^= (byte)b;
                h *= 1099511628211UL;
            }
            foreach (var b in Encoding.UTF8.GetBytes(pack)) Mix(b);
            Mix(0);
            foreach (var v in new[] { size, k, index, attempt })
                for (var i = 0; i < 32; i += 8) Mix(v >> i);
            return h;
        }

        /// <summary>One attempt. False when the solution search, k=2 pairing, repair or logic check fails; retry with the next seed.
        /// The level has no id or tier yet.</summary>
        public static bool TryGenerate(int size, int k, ulong seed, GenOptions opt, out Level level)
        {
            if (k < 1 || k > 2) throw new ArgumentOutOfRangeException(nameof(k));
            level = null;
            var rng = new Rng(seed);
            var cats = Solution(size, k, rng);
            var region = cats == null ? null : k == 1 ? Grow(size, cats, rng) : Pair(size, cats, rng);
            if (region == null || !Repair(size, k, region, cats, opt.repairIters, rng)) return false;
            var r = TechniqueSolver.SolveLogically(new Grid(size, k, region), opt.allowT6);
            if (!r.Solved) return false;
            level = new Level { size = size, k = k, regions = Letters(region), solution = cats, score = r.Score, tech = r.Tech };
            return true;
        }

        /// <summary>
        /// Main-pack order for one size bucket, levels <paramref name="first"/>..<paramref name="last"/> (plan S16, G1). Hard slots
        /// (×10, tier 2) take the top scores and easy slots (×5 from 15, tier 1) the bottom scores, each ascending; normal slots
        /// (tier 0) ramp evenly, ascending, through the candidates scoring strictly between the two (C2-g: ties are dropped).
        /// So inside a bucket every hard level beats every normal one and every easy level is below every normal one.
        /// Sets <c>tier</c>; throws when the candidates cannot fill the slots.
        /// </summary>
        public static Level[] Sawtooth(IEnumerable<Level> candidates, int first, int last)
        {
            var sorted = candidates.OrderBy(l => l.score).ToList(); // stable: input order breaks ties
            var slots = Enumerable.Range(first, last - first + 1).ToList();
            var hard = slots.Where(n => n % 10 == 0).ToList();
            var easy = slots.Where(n => n % 10 == 5 && n >= 15).ToList();
            var normal = slots.Except(hard).Except(easy).ToList();
            var top = sorted.Skip(sorted.Count - hard.Count).ToList();
            var bottom = sorted.Take(easy.Count).ToList();
            int lo = bottom.Count > 0 ? bottom.Last().score : int.MinValue, hi = top.Count > 0 ? top[0].score : int.MaxValue;
            var middle = sorted.Skip(bottom.Count).Take(sorted.Count - bottom.Count - top.Count).Where(l => l.score > lo && l.score < hi).ToList();
            if (middle.Count < normal.Count)
                throw new InvalidOperationException($"Sawtooth {first}..{last}: {middle.Count} candidates between scores {lo} and {hi} for {normal.Count} normal slots");

            var order = new Level[slots.Count];
            void Put(int slot, Level l, int tier)
            {
                l.tier = tier;
                order[slot - first] = l;
            }
            for (var i = 0; i < hard.Count; i++) Put(hard[i], top[i], 2);
            for (var i = 0; i < easy.Count; i++) Put(easy[i], bottom[i], 1);
            for (var i = 0; i < normal.Count; i++) Put(normal[i], middle[normal.Count == 1 ? 0 : i * (middle.Count - 1) / (normal.Count - 1)], 0);
            return order;
        }

        // Row by row: K columns at least 2 apart, no column past K, nothing touching the row above. Cells ascending.
        static int[] Solution(int n, int k, Rng rng)
        {
            var combos = k == 1
                ? Enumerable.Range(0, n).Select(c => new[] { c }).ToArray()
                : (from a in Enumerable.Range(0, n) from b in Enumerable.Range(a + 2, Math.Max(0, n - a - 2)) select new[] { a, b }).ToArray();
            var rows = new int[n][];
            var used = new int[n];
            var budget = 100000;
            return Place(0) ? rows.SelectMany((cs, r) => cs.Select(c => r * n + c)).ToArray() : null;

            bool Place(int r)
            {
                if (r == n) return true;
                var options = combos.Where(cs => cs.All(c => used[c] < k && (r == 0 || rows[r - 1].All(p => Math.Abs(p - c) > 1)))).ToList();
                rng.Shuffle(options);
                foreach (var cs in options)
                {
                    if (--budget < 0) return false;
                    rows[r] = cs;
                    foreach (var c in cs) used[c]++;
                    if (Feasible(r) && Place(r + 1)) return true;
                    foreach (var c in cs) used[c]--;
                }
                return false;
            }

            // Every column can still fit its missing cats into the rows left, one row apart.
            bool Feasible(int r)
            {
                for (var c = 0; c < n; c++)
                {
                    var span = n - r - 1 - (Array.IndexOf(rows[r], c) >= 0 ? 1 : 0);
                    if (k - used[c] > (span + 1) / 2) return false;
                }
                return true;
            }
        }

        // Random flood fill from the seeds: region i grows from seeds[i].
        static int[] Grow(int n, int[] seeds, Rng rng)
        {
            var region = Enumerable.Repeat(-1, n * n).ToArray();
            var frontier = new List<(int cell, int reg)>();
            for (var i = 0; i < seeds.Length; i++) region[seeds[i]] = i;
            for (var i = 0; i < seeds.Length; i++)
                foreach (var x in Orth(n, seeds[i])) frontier.Add((x, i));
            while (frontier.Count > 0)
            {
                var j = rng.Next(frontier.Count);
                var (cell, reg) = frontier[j];
                frontier[j] = frontier[frontier.Count - 1];
                frontier.RemoveAt(frontier.Count - 1);
                if (region[cell] >= 0) continue;
                region[cell] = reg;
                foreach (var x in Orth(n, cell))
                    if (region[x] < 0) frontier.Add((x, reg));
            }
            return region;
        }

        // k=2: grow one half-region per cat, then pair adjacent halves (perfect matching, fewest-options-first backtracking).
        static int[] Pair(int n, int[] cats, Rng rng)
        {
            var half = Grow(n, cats, rng);
            var m = cats.Length;
            var adj = new bool[m, m];
            for (var c = 0; c < n * n; c++)
                foreach (var x in Orth(n, c))
                    if (half[x] != half[c]) adj[half[c], half[x]] = true;
            var mate = Enumerable.Repeat(-1, m).ToArray();
            var budget = 10000;
            if (!Match()) return null;
            var id = new int[m];
            var next = 0;
            for (var i = 0; i < m; i++)
                if (i < mate[i]) id[i] = id[mate[i]] = next++;
            return half.Select(h => id[h]).ToArray();

            bool Match()
            {
                int best = -1, bestDeg = int.MaxValue;
                for (var i = 0; i < m; i++)
                {
                    if (mate[i] >= 0) continue;
                    var deg = Enumerable.Range(0, m).Count(j => mate[j] < 0 && adj[i, j]);
                    if (deg == 0) return false;
                    if (deg < bestDeg) (best, bestDeg) = (i, deg);
                }
                if (best < 0) return true;
                var options = Enumerable.Range(0, m).Where(j => mate[j] < 0 && adj[best, j]).ToList();
                rng.Shuffle(options);
                foreach (var j in options)
                {
                    if (--budget < 0) return false;
                    (mate[best], mate[j]) = (j, best);
                    if (Match()) return true;
                    mate[best] = mate[j] = -1;
                }
                return false;
            }
        }

        // Hill-climb: moving a cell to another region kills every alternate solution with a cat on it, so each round probes
        // the boundary cells most alternate solutions use and makes the move that leaves the fewest solutions.
        // Solution cats never move and regions stay contiguous, so each region keeps exactly K solution cats.
        static bool Repair(int n, int k, int[] region, int[] cats, int rounds, Rng rng)
        {
            var isCat = new bool[n * n];
            foreach (var c in cats) isCat[c] = true;
            List<int[]> sols = new List<int[]>(), probe = new List<int[]>(), best = new List<int[]>();
            var count = Count(n, k, region, sols);
            for (var round = 0; count > 1 && round < rounds; round++)
            {
                var tally = new int[n * n];
                foreach (var s in sols)
                foreach (var c in s)
                    if (!isCat[c]) tally[c]++;
                var cells = Enumerable.Range(0, n * n).Where(c => tally[c] > 0).ToList();
                rng.Shuffle(cells); // random tie-break under the stable sort below
                int bestCell = -1, bestTo = -1, bestCount = int.MaxValue, probed = 0;
                foreach (var c in cells.OrderByDescending(c => tally[c]))
                {
                    var from = region[c];
                    var targets = Orth(n, c).Select(x => region[x]).Where(t => t != from).Distinct().ToList();
                    if (targets.Count == 0 || !StaysConnected(n, region, c)) continue;
                    foreach (var to in targets)
                    {
                        region[c] = to;
                        var cnt = Count(n, k, region, probe);
                        region[c] = from;
                        if (cnt >= bestCount) continue;
                        (bestCell, bestTo, bestCount) = (c, to, cnt);
                        (best, probe) = (probe, best);
                    }
                    if (++probed == Probes) break;
                }
                if (bestCell < 0) return false;
                region[bestCell] = bestTo; // taken even if worse: escapes local minima, bounded by `rounds`
                count = bestCount;
                (sols, best) = (best, sols);
            }
            return count == 1;
        }

        static int Count(int n, int k, int[] region, List<int[]> solutions)
        {
            solutions.Clear();
            return Uniqueness.Count(new Grid(n, k, region), CountLimit, solutions);
        }

        // Is the rest of skip's region still orthogonally connected without it?
        static bool StaysConnected(int n, int[] region, int skip)
        {
            var reg = region[skip];
            int start = -1, size = 0;
            for (var c = 0; c < n * n; c++)
                if (c != skip && region[c] == reg) (start, size) = (c, size + 1);
            var seen = new bool[n * n];
            seen[skip] = seen[start] = true;
            var todo = new Stack<int>();
            todo.Push(start);
            var reached = 1;
            while (todo.Count > 0)
                foreach (var x in Orth(n, todo.Pop()))
                    if (!seen[x] && region[x] == reg)
                    {
                        seen[x] = true;
                        reached++;
                        todo.Push(x);
                    }
            return reached == size;
        }

        static IEnumerable<int> Orth(int n, int c)
        {
            if (c >= n) yield return c - n;
            if (c < n * n - n) yield return c + n;
            if (c % n > 0) yield return c - 1;
            if (c % n < n - 1) yield return c + 1;
        }

        // Canonical export: 'A' upward in first-occurrence order, so equal layouts give equal strings.
        static string Letters(int[] region)
        {
            var map = new Dictionary<int, char>();
            return new string(region.Select(r => map.TryGetValue(r, out var ch) ? ch : map[r] = (char)('A' + map.Count)).ToArray());
        }

        sealed class Rng // splitmix64
        {
            ulong s;
            public Rng(ulong seed) => s = seed;

            public int Next(int n)
            {
                var z = s += 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return (int)((z ^ (z >> 31)) % (ulong)n);
            }

            public void Shuffle<T>(IList<T> a)
            {
                for (var i = a.Count - 1; i > 0; i--)
                {
                    var j = Next(i + 1);
                    (a[i], a[j]) = (a[j], a[i]);
                }
            }
        }
    }
}
