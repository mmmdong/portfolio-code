using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nyangjari.App;
using Nyangjari.Core;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Nyangjari.EditorTools
{
    /// <summary>
    /// Offline level packs (plan S11/S16/S17, R1, R9). Level i of a pack comes from <c>Generator.Seed(pack, size, k, i, attempt)</c>,
    /// attempt 0.. until <c>TryGenerate</c> accepts. Workers (<c>Task.Run</c> + <c>Parallel.For</c>) append each level to a JSONL cache,
    /// <c>Library/NyangjariGen/&lt;pack&gt;.jsonl</c>, keyed by (size, k, i) and independent of the limit, so reruns and larger limits resume.
    /// The pack JSON (LevelPack, one level per line) is written, imported and assigned to GameConfigAsset on the main thread,
    /// with <c>Reports/difficulty-&lt;pack&gt;.csv</c> (one row per level) next to the project.
    /// Assembly reloads stay locked while it runs; a forced reload or <c>Nyangjari/Levels/Cancel Generation</c> cancels.
    /// </summary>
    public static class LevelGenMenu
    {
        const string CacheDir = "Library/NyangjariGen", OutDir = "Assets/Content/Levels", ReportDir = "Reports", ConfigPath = "Assets/Content/GameConfig.asset";
        const int LogEvery = 10;

        /// <summary><c>buckets</c>: consecutive 1-based level ranges ending at <c>last</c>, each with one size, k and T6 policy.</summary>
        sealed class PackSpec
        {
            public string name, configField;
            /// <summary>0-based pack position → level id.</summary>
            public Func<int, string> id;
            public (int last, int size, int k, bool allowT6)[] buckets;
            /// <summary>×1.3 candidates per bucket, ordered by <see cref="Generator.Sawtooth"/> (main). Candidates past a bucket's
            /// last level take the next indices, so every bucket of a sawtooth pack needs its own size (cache key size, k, index).</summary>
            public bool sawtooth;
            /// <summary>Otherwise: ascending score inside each bucket, or index order.</summary>
            public bool ascending;
        }

        static readonly PackSpec[] Packs =
        {
            // G2 sizes; T6 policy (plan §1c): main ≥ 151 and two-cat only.
            new PackSpec
            {
                name = "main", configField = "mainPack", id = i => $"m{i + 1:0000}", sawtooth = true, buckets = new[]
                {
                    (5, 5, 1, false), (10, 6, 1, false), (50, 7, 1, false), (150, 8, 1, false),
                    (300, 9, 1, true), (650, 10, 1, true), (1000, 11, 1, true),
                },
            },
            // One level per Daily.Index; index order, so the year has no difficulty trend.
            new PackSpec { name = "daily", configField = "dailyPack", id = i => $"d{i + 1:000}", buckets = new[] { (365, 8, 1, false) } },
            // WeeklyEvent: event e (0-based) level n at e*20 + n-1; G7 sizes, easiest first inside each size.
            new PackSpec
            {
                name = "events", configField = "eventsPack", id = i => $"e{i / 20 + 1}_{i % 20 + 1:00}", ascending = true,
                buckets = Enumerable.Range(0, 3).SelectMany(e => new[] { (e * 20 + 7, 7, 1, false), (e * 20 + 14, 8, 1, false), (e * 20 + 20, 9, 1, false) }).ToArray(),
            },
            // G12: score ascending, no sawtooth.
            new PackSpec { name = "twocat", configField = "twoCatPack", id = i => $"t{i + 1:000}", ascending = true, buckets = new[] { (200, 10, 2, true) } },
        };

        [Serializable]
        sealed class Entry
        {
            public int index;
            public Level level;
        }

        static CancellationTokenSource running;

        [MenuItem("Nyangjari/Levels/Generate Main")]
        static void GenerateMain() => Generate("main");

        [MenuItem("Nyangjari/Levels/Generate Daily")]
        static void GenerateDaily() => Generate("daily");

        [MenuItem("Nyangjari/Levels/Generate Events")]
        static void GenerateEvents() => Generate("events");

        [MenuItem("Nyangjari/Levels/Generate Two-Cat")]
        static void GenerateTwoCat() => Generate("twocat");

        [MenuItem("Nyangjari/Levels/Cancel Generation")]
        static void Cancel() => running?.Cancel();

        /// <summary>Starts generating levels 1..<paramref name="limit"/> of <paramref name="pack"/> in the background and returns at once.
        /// Logs "resumed X/Y", progress every <see cref="LogEvery"/> new levels, then "[LevelGen] &lt;pack&gt;: done". Main thread only.</summary>
        public static void Generate(string pack, int limit = int.MaxValue)
        {
            if (running != null)
            {
                Debug.LogWarning("[LevelGen] a run is already in progress");
                return;
            }
            var spec = Packs.Single(p => p.name == pack);
            var jobs = new List<(int bucket, int index, int size, int k, bool allowT6)>();
            var bounds = new List<(int first, int last)>();
            for (int b = 0, from = 1; b < spec.buckets.Length && from <= limit; from = spec.buckets[b].last + 1, b++)
            {
                var (last, size, k, allowT6) = spec.buckets[b];
                bounds.Add((from, Math.Min(last, limit)));
                var slots = Math.Min(last, limit) - from + 1;
                var candidates = spec.sawtooth ? (slots * 13 + 9) / 10 : slots; // ceil(×1.3)
                for (var i = from; i < from + candidates; i++) jobs.Add((b, i, size, k, allowT6));
            }

            Directory.CreateDirectory(CacheDir);
            var cachePath = $"{CacheDir}/{pack}.jsonl";
            var cache = new Dictionary<(int size, int k, int index), Level>();
            if (File.Exists(cachePath))
                foreach (var line in File.ReadLines(cachePath))
                {
                    Entry e = null;
                    try { e = JsonUtility.FromJson<Entry>(line); }
                    catch (Exception) { } // a line cut short by an aborted run: that level is regenerated
                    if (e?.level?.solution?.Length > 0) cache[(e.level.size, e.level.k, e.index)] = e.level;
                }
            var todo = jobs.Where(j => !cache.ContainsKey((j.size, j.k, j.index))).ToList();
            Debug.Log($"[LevelGen] {pack}: resumed {jobs.Count - todo.Count}/{jobs.Count}");

            var cts = running = new CancellationTokenSource();
            var watch = Stopwatch.StartNew();
            var done = 0;
            var writer = new StreamWriter(cachePath, true) { AutoFlush = true };
            EditorApplication.LockReloadAssemblies();
            // TryGenerate has no shared state; the writer lock also guards `cache` and `done`.
            var task = Task.Run(() => Parallel.For(0, todo.Count, new ParallelOptions { CancellationToken = cts.Token }, j =>
            {
                var (_, index, size, k, allowT6) = todo[j];
                var opt = new GenOptions { allowT6 = allowT6 };
                for (var attempt = 0; !cts.IsCancellationRequested; attempt++)
                {
                    if (!Generator.TryGenerate(size, k, Generator.Seed(pack, size, k, index, attempt), opt, out var level)) continue;
                    lock (writer)
                    {
                        writer.WriteLine(JsonUtility.ToJson(new Entry { index = index, level = level }));
                        cache[(size, k, index)] = level;
                        if (++done % LogEvery == 0) Debug.Log($"[LevelGen] {pack}: {done}/{todo.Count} new, {watch.Elapsed.TotalSeconds:0}s");
                    }
                    return;
                }
            }));
            AssemblyReloadEvents.beforeAssemblyReload += OnReload;
            EditorApplication.update += Poll; // main-thread poll: delayCall += from a worker thread is not thread-safe

            void OnReload()
            {
                cts.Cancel();
                Finish(); // the domain is going: release the lock now, the cache keeps every finished level
            }

            void Poll()
            {
                if (!task.IsCompleted) return;
                try
                {
                    if (cts.IsCancellationRequested) Debug.LogWarning($"[LevelGen] {pack}: cancelled after {done}/{todo.Count} new; rerun to resume");
                    else if (task.IsFaulted) Debug.LogException(task.Exception);
                    else Write(spec, bounds, jobs.Select(j => (j.bucket, cache[(j.size, j.k, j.index)])), watch.Elapsed.TotalSeconds, todo.Count);
                }
                finally { Finish(); }
            }

            void Finish()
            {
                if (running != cts) return;
                running = null;
                EditorApplication.update -= Poll;
                AssemblyReloadEvents.beforeAssemblyReload -= OnReload;
                lock (writer) writer.Dispose();
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        static void Write(PackSpec spec, List<(int first, int last)> bounds, IEnumerable<(int bucket, Level level)> generated, double seconds, int fresh)
        {
            var levels = generated.GroupBy(g => g.bucket, g => g.level).SelectMany(b =>
                spec.sawtooth ? Generator.Sawtooth(b, bounds[b.Key].first, bounds[b.Key].last)
                : spec.ascending ? b.OrderBy(l => l.score) : (IEnumerable<Level>)b).ToList();
            for (var i = 0; i < levels.Count; i++) levels[i].id = spec.id(i);

            var path = $"{OutDir}/{spec.name}.json";
            Directory.CreateDirectory(OutDir);
            File.WriteAllText(path, "{\"levels\":[\n" + string.Join(",\n", levels.Select(l => JsonUtility.ToJson(l))) + "\n]}\n");
            AssetDatabase.ImportAsset(path);
            var config = AssetDatabase.LoadAssetAtPath<GameConfigAsset>(ConfigPath);
            var so = new SerializedObject(config);
            so.FindProperty(spec.configField).objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if (so.ApplyModifiedProperties()) AssetDatabase.SaveAssetIfDirty(config);
            Directory.CreateDirectory(ReportDir);
            File.WriteAllLines($"{ReportDir}/difficulty-{spec.name}.csv", new[] { "id,level,size,k,tier,score,tech" }
                .Concat(levels.Select((l, i) => $"{l.id},{i + 1},{l.size},{l.k},{l.tier},{l.score},{l.tech}")));
            Debug.Log($"[LevelGen] {spec.name}: done, {levels.Count} levels ({fresh} new) in {seconds:0.0}s -> {path} ({new FileInfo(path).Length} bytes)");
        }
    }
}
