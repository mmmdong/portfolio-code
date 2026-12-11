using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Nyangjari.Core;
using UnityEngine;

namespace Nyangjari.Tests
{
    public class GeneratorTests
    {
        const int MaxAttempts = 100;

        // First level the seeds (pack "test", size, k, index, attempt 0..) accept.
        internal static Level Gen(int size, int k, int index, bool allowT6)
        {
            var opt = new GenOptions { allowT6 = allowT6 };
            for (var a = 0; a < MaxAttempts; a++)
                if (Generator.TryGenerate(size, k, Generator.Seed("test", size, k, index, a), opt, out var l)) return l;
            Assert.Fail($"no {size}x{size} k={k} level in {MaxAttempts} attempts");
            return null;
        }

        // Two levels per size 5..9 (k=1, T1–T5) and one 10×10 k=2 (T6 allowed), generated once for all tests.
        static List<Level> samples;
        static List<Level> Samples => samples ??= Enumerable.Range(5, 5)
            .SelectMany(n => new[] { Gen(n, 1, 0, false), Gen(n, 1, 1, false) })
            .Append(Gen(10, 2, 0, true)).ToList();

        static void AssertUniqueAndLogic(Level l, bool allowT6)
        {
            var name = $"{l.size}x{l.size} k={l.k} {l.regions}";
            Assert.IsTrue(Rules.IsValidSolution(l.Grid, l.solution), name);
            Assert.AreEqual(1, Uniqueness.Count(l.Grid), name);
            var r = TechniqueSolver.SolveLogically(l.Grid, allowT6);
            Assert.IsTrue(r.Solved, name);
            Assert.AreEqual(l.solution, r.State.Cats.ToArray(), name);
            Assert.AreEqual(r.Score, l.score, name);
            Assert.AreEqual(r.Tech, l.tech, name);
        }

        static bool Contiguous(Level l, char letter)
        {
            int n = l.size, start = l.regions.IndexOf(letter);
            var seen = new HashSet<int> { start };
            var todo = new Stack<int>(seen);
            while (todo.Count > 0)
            {
                var c = todo.Pop();
                foreach (var x in new[] { c - n, c + n, c % n > 0 ? c - 1 : -1, c % n < n - 1 ? c + 1 : -1 })
                    if (x >= 0 && x < n * n && l.regions[x] == letter && seen.Add(x)) todo.Push(x);
            }
            return seen.Count == l.regions.Count(ch => ch == letter);
        }

        [Test]
        public void SameSeed_SameLevel()
        {
            // FNV-1a 64 over UTF-8 "main", a 0 byte, then size, k, index, attempt as little-endian int32 (value computed independently).
            Assert.AreEqual(0x7768039A7471236CUL, Generator.Seed("main", 5, 1, 0, 0));
            Assert.AreNotEqual(Generator.Seed("main", 5, 1, 0, 0), Generator.Seed("main", 5, 1, 0, 1));

            Assert.AreEqual(JsonUtility.ToJson(Gen(8, 1, 0, false)), JsonUtility.ToJson(Gen(8, 1, 0, false)));
            Assert.AreNotEqual(Gen(8, 1, 0, false).regions, Gen(8, 1, 1, false).regions);
        }

        [Test]
        public void Sizes5to9_K1_UniqueAndLogic()
        {
            var k1 = Samples.Where(l => l.k == 1).ToList();
            Assert.AreEqual(new[] { 5, 5, 6, 6, 7, 7, 8, 8, 9, 9 }, k1.Select(l => l.size));
            foreach (var l in k1) AssertUniqueAndLogic(l, false);
        }

        [Test]
        public void Size10_K2_UniqueAndLogic()
        {
            var l = Samples.Single(x => x.k == 2);
            Assert.AreEqual(10, l.size);
            Assert.AreEqual(20, l.solution.Length);
            AssertUniqueAndLogic(l, true);
        }

        [Test]
        public void Regions_ContiguousAndCountN()
        {
            foreach (var l in Samples)
            {
                Assert.AreEqual(l.size * l.size, l.regions.Length);
                var letters = l.regions.Distinct().ToList();
                Assert.AreEqual(Enumerable.Range(0, l.size).Select(i => (char)('A' + i)), letters, "n regions, first-occurrence order: " + l.regions);
                foreach (var ch in letters) Assert.IsTrue(Contiguous(l, ch), $"region {ch} split: {l.regions}");
            }
        }

        [Test]
        public void EachRegion_HasKSolutionCats()
        {
            foreach (var l in Samples)
            foreach (var ch in l.regions.Distinct())
                Assert.AreEqual(l.k, l.solution.Count(c => l.regions[c] == ch), $"region {ch}: {l.regions}");
        }
    }
}
